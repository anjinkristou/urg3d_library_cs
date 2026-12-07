using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Urg3d;
using Urg3d.Models;

namespace PointCloudViewer;

public partial class MainWindow : Window
{
    private WriteableBitmap? bitmap; // sized to the view in device pixels, so mouse positions map 1:1
    private int[] pixels = [];
    private double scale = 1; // device pixels per WPF unit
    // Latest points for each (horizontal field, vertical field, line), so high interlace settings still update smoothly.
    private readonly Dictionary<(int, int, int), MeasurementPoint[]> lines = new();
    private readonly CancellationTokenSource lifetime = new();
    private Urg3dClient? sensor;
    private InterlaceSettings? original;
    private bool interlaceChanged; // set by Apply interlace; only then is the original put back on disconnect
    private CancellationTokenSource? reading;
    private Task reader = Task.CompletedTask;
    private double yaw, pitch, zoom; // zoom: device pixels per metre at the target's depth
    private Vector3 target; // the point the view is centered on, in sensor coordinates
    private MouseButton? dragButton;
    private Point last;
    private Point? hover;
    private readonly List<TextBlock> gridLabels = []; // reused between redraws
    private MeasurementPoint? picked; // front-most point under the cursor in the last redraw
    private Vector3 pivot; // point under the cursor when a drag starts, in sensor coordinates: the rotation center, or the point a pan moves with
    private (double U, double V) pivotAt; // where the pivot stays on screen during a rotation
    private double colorMin, colorMax = 1; // height/intensity scale, taken from all points held in the previous redraw
    private static readonly Brush RampBrush = new LinearGradientBrush(new GradientStopCollection
        { new(Color.FromRgb(0, 0, 255), 0), new(Color.FromRgb(127, 255, 127), 0.5), new(Color.FromRgb(255, 0, 0), 1) }, 0);
    private static readonly Brush GrayBrush = new LinearGradientBrush(Color.FromRgb(40, 40, 40), Colors.White, 0);
    // One averaged IMU reading per auxiliary packet, newest last.
    private readonly Queue<ImuReading> imu = new();
    private readonly record struct ImuReading(double[] Accel, double[] Gyro, double? Celsius);
    private const int ImuHistory = 500; // about 5 s at the YVT-35LX rate of 100 packets/s
    private readonly int[] intensityHistogram = new int[4096]; // 16-count bins over the 16-bit intensity range
    private long received, shown;
    private double frameSeconds = 0.033; // smoothed time between redraws
    private long lastCount; // points held at the previous redraw
    private long interactingUntil; // Environment.TickCount64 until which a wheel zoom counts as navigation
    private bool Navigating => dragButton is not null || Environment.TickCount64 < interactingUntil;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); // time since the previous redraw ended, for the status bar
    private long redrawStarted; // Stopwatch timestamp of the latest redraw
    private int[] background = []; // grid and axes for backgroundCamera
    private Camera? backgroundCamera;
    private const float Extent = 35; // the grid covers ±35 m, the sensor's range
    private static readonly double[] Steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 20]; // grid spacings and label steps, in metres
    private bool closeRequested;

    public MainWindow()
    {
        InitializeComponent();
        for (int i = 1; i <= 20; i++) Horizontal.Items.Add(i);
        for (int i = 1; i <= 10; i++) Vertical.Items.Add(i);
        Loaded += (_, _) => ResetView();
        UpdateImuPanel();
        // Redraw in step with WPF's frame updates (a DispatcherTimer rounds up to 15.6 ms ticks and stutters):
        // every frame while navigating, about 30 times a second otherwise to save CPU.
        CompositionTarget.Rendering += (_, _) =>
        {
            if (Navigating || System.Diagnostics.Stopwatch.GetElapsedTime(redrawStarted).TotalMilliseconds >= 30) Render();
        };
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await Busy(sensor is null ? ConnectAsync : DisconnectAsync);

    private async void Apply_Click(object sender, RoutedEventArgs e) => await RestartReadingAsync(client =>
    {
        interlaceChanged = true;
        return client.SetInterlaceAsync((int)(Horizontal.SelectedItem ?? 1), (int)(Vertical.SelectedItem ?? 1), lifetime.Token);
    });

    private async void Imu_Click(object sender, RoutedEventArgs e)
    {
        if (sensor is not null) await RestartReadingAsync();
        else UpdateImuPanel();
    }

    // Stops reading, applies an optional change, and starts again.
    private Task RestartReadingAsync(Func<Urg3dClient, Task>? change = null) => Busy(async () =>
    {
        await StopReadingAsync();
        if (sensor is not { } client) return; // the stream failed meanwhile and disconnected; its message is already shown
        if (change is not null) await change(client);
        await StartReadingAsync();
    });

    private async Task ConnectAsync()
    {
        sensor = new Urg3dClient();
        try
        {
            await sensor.ConnectAsync(Host.Text.Trim(), cancellationToken: lifetime.Token);
            var info = await sensor.GetSensorInfoAsync(lifetime.Token);
            Info.Text = $"{info.Vendor}  |  {info.Product}  |  Serial {info.SerialNumber}  |  Firmware {info.FirmwareVersion}  |  Protocol {info.ProtocolVersion}";
            Status.Text = "Waiting for the sensor to become ready…";
            await sensor.WaitUntilReadyAsync(cancellationToken: lifetime.Token);
            await sensor.InitializeAsync(lifetime.Token);
            original = await sensor.GetInterlaceAsync(lifetime.Token);
            Horizontal.SelectedItem = original.Horizontal;
            Vertical.SelectedItem = original.Vertical;
            await StartReadingAsync();
            ConnectButton.Content = "Disconnect";
            Status.Text = "";
        }
        catch { await DisconnectAsync(); throw; }
    }

    private async Task DisconnectAsync()
    {
        if (sensor is not { } client) return;
        sensor = null;
        try
        {
            await StopReadingAsync();
            // Interlace changes persist on the sensor; put back what we found.
            if (interlaceChanged && original is not null && await client.GetInterlaceAsync() != original)
                await client.SetInterlaceAsync(original.Horizontal, original.Vertical);
        }
        finally
        {
            await client.DisposeAsync();
            original = null;
            interlaceChanged = false;
            ConnectButton.Content = "Connect";
            Info.Text = "Not connected";
        }
    }

    private async Task StartReadingAsync()
    {
        lock (lines) lines.Clear();
        lock (imu) imu.Clear();
        var client = sensor!;
        await client.StartAsync(includeAuxiliary: ImuToggle.IsChecked == true, cancellationToken: lifetime.Token);
        reading = new CancellationTokenSource();
        var token = reading.Token;
        // Read off the UI thread: a UI stall must never back up the sensor queue.
        reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var data in client.ReadDataAsync(token))
                    if (data is MeasurementLine line)
                        lock (lines) { lines[(line.HorizontalField, line.VerticalField, line.LineNumber)] = line.Points.ToArray(); received++; }
                    else if (data is AuxiliaryBatch { Samples.Count: > 0 } batch)
                    {
                        var entry = Average(batch.Samples);
                        lock (imu) { imu.Enqueue(entry); if (imu.Count > ImuHistory) imu.Dequeue(); }
                    }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { _ = Dispatcher.InvokeAsync(() => StreamFailed(ex)); }
        });
    }

    private async Task StopReadingAsync()
    {
        reading?.Cancel();
        await reader;
        reading = null;
    }

    private async void StreamFailed(Exception error) => await Busy(async () =>
    {
        string note = "";
        // The failed connection cannot restore the interlace setting; say so rather than hide the stream error.
        try { await DisconnectAsync(); }
        catch { note = " The original interlace setting was not restored; connect again to set it back."; }
        Status.Text = $"Stream stopped: {error.Message}{note}";
    });

    private async Task Busy(Func<Task> action)
    {
        ConnectButton.IsEnabled = ApplyButton.IsEnabled = ImuToggle.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { if (!closeRequested) Status.Text = ex.Message; }
        finally
        {
            ConnectButton.IsEnabled = ImuToggle.IsEnabled = true;
            ApplyButton.IsEnabled = sensor is not null;
            if (closeRequested) Close();
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        closeRequested = true;
        if (ConnectButton.IsEnabled && sensor is null) return;
        e.Cancel = true; // stop acquisition and restore settings first; Busy closes the window afterwards
        lifetime.Cancel();
        if (ConnectButton.IsEnabled) await Busy(DisconnectAsync);
    }

    private void ResetView()
    {
        yaw = Math.PI / 2; // look along +X, the sensor's forward axis
        pitch = 0.3;
        zoom = 60 * scale;
        target = Vector3.Zero;
    }

    private void Render()
    {
        if (bitmap is null) return;
        redrawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), sp = Math.Sin(pitch);
        var camera = CurrentCamera();

        void Plot(double u, double v, int color, int size)
        {
            int x = (int)u - size / 2, y = (int)v - size / 2;
            if (x < 0 || y < 0 || x + size > w || y + size > h) return;
            for (int dy = 0; dy < size; dy++)
                for (int dx = 0; dx < size; dx++) pixels[(y + dy) * w + x + dx] = color;
        }

        // Draws only the part inside the view (Liang-Barsky clipping), so long grid lines stay cheap and solid.
        void Line((double U, double V) a, (double U, double V) b, int color, int size)
        {
            double du = b.U - a.U, dv = b.V - a.V, t0 = 0, t1 = 1;
            bool Clip(double p, double q)
            {
                if (p == 0) return q >= 0;
                double r = q / p;
                if (p < 0) { if (r > t1) return false; t0 = Math.Max(t0, r); }
                else { if (r < t0) return false; t1 = Math.Min(t1, r); }
                return true;
            }
            if (!(Clip(-du, a.U) && Clip(du, w - 1 - a.U) && Clip(-dv, a.V) && Clip(dv, h - 1 - a.V))) return;
            int steps = (int)(Math.Max(Math.Abs(du), Math.Abs(dv)) * (t1 - t0)) + 1;
            for (int i = 0; i <= steps; i++)
            {
                double t = t0 + (t1 - t0) * i / steps;
                Plot(a.U + du * t, a.V + dv * t, color, size);
            }
        }

        // A 3D segment, cut where it passes behind the camera.
        void Line3(Vector3 a, Vector3 b, int color, int size)
        {
            double da = camera.Distance + camera.Depth(a) - 2 * Camera.Near, db = camera.Distance + camera.Depth(b) - 2 * Camera.Near; // cut with a margin, so rounding never leaves an end behind
            if (da < 0 && db < 0) return;
            if (da < 0) a = Vector3.Lerp(a, b, (float)(da / (da - db)));
            else if (db < 0) b = Vector3.Lerp(b, a, (float)(db / (db - da)));
            Line(camera.Project(a), camera.Project(b), color, size);
        }

        // The grid and axes change only with the camera, so they are drawn into a cached background that starts each redraw.
        if (camera == backgroundCamera && background.Length == pixels.Length) Array.Copy(background, pixels, pixels.Length);
        else
        {
            Array.Clear(pixels);
            // Grid on the sensor's XY plane (z = 0), ±35 m. Spacing follows the zoom in 1-2-5 steps with
            // brighter lines every power of ten; a set of parallel lines fades out where tilt and distance pack it tightly.
            double minor = 10;
            foreach (double step in Steps)
                if (step * zoom >= 40 * scale || step == 10) { minor = step; break; }
            double major = Math.Pow(10, Math.Floor(Math.Log10(minor) + 1e-9) + 1);
            void Grid(bool constantX, double tilt)
            {
                const int Pieces = 28; // each line is drawn in 2.5 m pieces, so it fades with distance in a perspective view
                int last = (int)Math.Floor(Extent / minor + 1e-9);
                for (int k = -last; k <= last; k++)
                {
                    float c = (float)(k * minor);
                    bool isMajor = Math.Abs(c / major - Math.Round(c / major)) < 1e-6;
                    for (int i = 0; i < Pieces; i++)
                    {
                        float t0 = (float)(-Extent + 2 * Extent * i / Pieces), t1 = (float)(-Extent + 2 * Extent * (i + 1) / Pieces);
                        Vector3 a = constantX ? new(c, t0, 0) : new(t0, c, 0), b = constantX ? new(c, t1, 0) : new(t1, c, 0);
                        double pixelsPerMetre = camera.Scale(camera.Depth((a + b) / 2));
                        if (!(pixelsPerMetre >= 0)) pixelsPerMetre = double.MaxValue; // middle behind the camera: the visible part is close
                        double fade = c == 0 ? 1 : Math.Clamp(((isMajor ? major : minor) * pixelsPerMetre * tilt - 4 * scale) / (12 * scale), 0, 1);
                        int gray = (int)(fade * (c == 0 ? 0x70 : isMajor ? 0x58 : 0x30));
                        if (gray >= 4) Line3(a, b, gray * 0x010101, 1);
                    }
                }
            }
            // Screen distance between neighbouring lines of each set, per metre of spacing and pixel per metre of scale.
            Grid(true, Math.Abs(sp) / Math.Max(Math.Sqrt(sy * sy + cy * cy * sp * sp), 1e-9));
            Grid(false, Math.Abs(sp) / Math.Max(Math.Sqrt(cy * cy + sy * sy * sp * sp), 1e-9));
            Vector3[] corners = [new(-Extent, -Extent, 0), new(Extent, -Extent, 0), new(Extent, Extent, 0), new(-Extent, Extent, 0)];
            for (int i = 0; i < 4; i++) Line3(corners[i], corners[(i + 1) % 4], 0x585858, 1);
            UpdateGridLabels(camera, w, h, minor);
            GridInfo.Text = FormattableString.Invariant($"Grid: {minor:0.#} m, brighter every {major:0.#} m, ±{Extent:0} m on the sensor XY plane");

            // X/Y/Z axes 1 m long from the sensor origin.
            void Axis(TextBlock label, Vector3 end, int color)
            {
                Line3(Vector3.Zero, end, color, 2);
                var (u, v) = camera.Project(end);
                label.Visibility = double.IsNaN(u) ? Visibility.Hidden : Visibility.Visible;
                Canvas.SetLeft(label, u / scale + 3);
                Canvas.SetTop(label, v / scale - 9);
            }
            Axis(LabelX, Vector3.UnitX, 0xFF5050);
            Axis(LabelY, Vector3.UnitY, 0x50FF50);
            Axis(LabelZ, Vector3.UnitZ, 0x5080FF);
            if (background.Length != pixels.Length) background = new int[pixels.Length];
            Array.Copy(pixels, background, pixels.Length);
            backgroundCamera = camera;
        }

        int count = 0, sampled = 0, mode = ColorBy.SelectedIndex; // 0 range, 1 height, 2 intensity
        double low = colorMin, span = Math.Max(colorMax - colorMin, 1e-6), nextMin = double.MaxValue, nextMax = double.MinValue;
        // Intensity spans more than a decade (dark surfaces to retroreflectors), so it is shown on a log scale.
        double logLow = Math.Log(Math.Max(colorMin, 1)), logSpan = Math.Max(Math.Log(Math.Max(colorMax, 1)) - logLow, 1e-6);
        Array.Clear(intensityHistogram);
        MeasurementPoint? nearest = null;
        (double U, double V) nearestAt = default;
        double radius = 6 * 6 * scale * scale, best = double.MaxValue; // pick the front-most point within 6 units of the cursor
        // While navigating a dense cloud, draw an even subset of about 150,000 points so the view keeps up with the mouse.
        // The color scale then comes from the same subset, which gives practically the same range.
        int stride = Navigating ? (int)Math.Max(1, lastCount / 150_000) : 1;
        // Draw from a snapshot of the per-line arrays (never modified, only replaced), so the reader is not blocked while drawing.
        MeasurementPoint[][] snapshot;
        lock (lines) snapshot = [.. lines.Values];
        // Camera.Project inlined for the point loop, which runs for every point on every redraw.
        double tx = target.X, ty = target.Y, tz = target.Z, rx = camera.Right.X, ry = camera.Right.Y;
        double ux = camera.Up.X, uy = camera.Up.Y, uz = camera.Up.Z, ax = camera.Ahead.X, ay = camera.Ahead.Y, az = camera.Ahead.Z;
        double inverseDistance = 1 / camera.Distance, minDepth = Camera.Near - camera.Distance;
        // Intensity colors per 16-count histogram bin, so the log is taken 4096 times per redraw instead of once per point.
        if (mode == 2)
            for (int bin = 0; bin < grayByBin.Length; bin++) grayByBin[bin] = Gray((Math.Log(bin * 16 + 8) - logLow) / logSpan);
        int[] canvas = pixels;
        int next = 0; // index of the next point to draw in the current line, when drawing every stride-th point
        foreach (var points in snapshot)
        {
            count += points.Length;
            int i = next;
            for (; i < points.Length; i += stride)
            {
                var p = points[i];
                sampled++;
                double value = mode == 1 ? p.Z : mode == 2 ? p.Intensity ?? 0 : p.RangeM;
                nextMin = Math.Min(nextMin, value);
                nextMax = Math.Max(nextMax, value);
                if (mode == 2) intensityHistogram[(int)value >> 4]++;
                double x = p.X - tx, y = p.Y - ty, z = p.Z - tz, depth = x * ax + y * ay + z * az;
                if (depth < minDepth) continue; // behind the camera
                double s = zoom / (1 + depth * inverseDistance);
                (double U, double V) at = (camera.CenterU + (x * rx + y * ry) * s, camera.CenterV - (x * ux + y * uy + z * uz) * s);
                int color = mode switch { 1 => RampColor((value - low) / span), 2 => grayByBin[(int)value >> 4], _ => RampColor(value / 10) };
                // A 2x2 dot; out-of-range coordinates wrap to large unsigned values and fail the bounds test.
                int px = (int)at.U - 1, py = (int)at.V - 1;
                if ((uint)px < (uint)(w - 1) && (uint)py < (uint)(h - 1))
                {
                    int o = py * w + px;
                    canvas[o] = canvas[o + 1] = canvas[o + w] = canvas[o + w + 1] = color;
                }
                if (hover is { } m && dragButton is null)
                {
                    double d = (at.U - m.X) * (at.U - m.X) + (at.V - m.Y) * (at.V - m.Y);
                    if (d < radius && depth < best) { best = depth; nearest = p; nearestAt = at; }
                }
            }
            next = i - points.Length;
        }
        lastCount = count;
        if (sampled > 0) (colorMin, colorMax) = mode == 2 ? IntensityPercentiles(sampled) : (nextMin, nextMax);
        (LegendLow.Text, LegendHigh.Text, Legend.Fill, LegendNote.Text) = mode switch
        {
            _ when count == 0 => ("", "", (Brush?)null, ""),
            1 => (FormattableString.Invariant($"{colorMin:F2} m"), FormattableString.Invariant($"{colorMax:F2} m"), RampBrush, "height, lowest to highest point"),
            2 => (colorMin.ToString("N0"), colorMax.ToString("N0"), GrayBrush, "intensity, log scale, 2nd to 99.5th percentile"),
            _ => ("0 m", "10 m", RampBrush, "range"),
        };
        if (sensor is not null)
            Stats.Text = $"{count:N0} points  |  {(received - shown) / clock.Elapsed.TotalSeconds:N0} lines/s  |  {1 / frameSeconds:N0} redraws/s";
        frameSeconds = 0.9 * frameSeconds + 0.1 * clock.Elapsed.TotalSeconds;
        shown = received;
        clock.Restart();
        if (dragButton is null) picked = nearest;
        if (dragButton == MouseButton.Left) Plot(pivotAt.U, pivotAt.V, 0xFFD040, 6);
        if (nearest is { } q)
        {
            Plot(nearestAt.U, nearestAt.V, 0xFFFFFF, 6);
            Pointer.Text = FormattableString.Invariant(
                $"X {q.X:F3} m   Y {q.Y:F3} m   Z {q.Z:F3} m   |   range {q.RangeM:F3} m   horizontal {double.RadiansToDegrees(q.HorizontalRad):F2}°   vertical {double.RadiansToDegrees(q.VerticalRad):F2}°   intensity {q.Intensity}");
        }
        else Pointer.Text = "Hover over a point to see its coordinates.";
        bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
        UpdateImuPanel();
    }

    // Distance labels along the X and Y axes on grid lines, in 1-2-5 steps at least 70 units apart so they never overlap.
    // The step is chosen at each label's own scale, so in perspective distant labels thin out to round values.
    private void UpdateGridLabels(Camera camera, int w, int h, double minor)
    {
        int used = 0;
        foreach (bool alongX in (bool[])[true, false])
        {
            Vector3 At(double c) => alongX ? new((float)c, 0, 0) : new(0, (float)c, 0);
            int last = (int)Math.Floor(Extent / minor + 1e-9);
            for (int k = -last; k <= last; k++)
            {
                if (k == 0) continue;
                double c = k * minor;
                var (u, v) = camera.Project(At(c));
                if (!(u >= 0 && v >= 0 && u < w && v < h)) continue;
                var (u2, v2) = camera.Project(At(c + minor));
                double perMetre = double.Hypot(u2 - u, v2 - v) / minor;
                double step = double.NaN;
                foreach (double candidate in Steps)
                {
                    double lines = candidate / minor;
                    if (lines >= 1 - 1e-9 && Math.Abs(lines - Math.Round(lines)) < 1e-9 && candidate * perMetre >= 70 * scale) { step = candidate; break; }
                }
                if (!(Math.Abs(c / step - Math.Round(c / step)) < 1e-6)) continue; // also skips NaN: no step fits here
                if (used == gridLabels.Count)
                {
                    var created = new TextBlock { Foreground = Brushes.Gray, FontSize = 10 };
                    GridLabels.Children.Add(created);
                    gridLabels.Add(created);
                }
                var label = gridLabels[used++];
                label.Text = FormattableString.Invariant($"{(alongX ? "X" : "Y")} {c:0.#} m");
                label.Visibility = Visibility.Visible;
                Canvas.SetLeft(label, u / scale + 2);
                Canvas.SetTop(label, v / scale + 1);
            }
        }
        for (int i = used; i < gridLabels.Count; i++) gridLabels[i].Visibility = Visibility.Collapsed;
    }

    // The IMU samples at 1 kHz and vibrates with the scanning head, so each packet is averaged into one reading.
    private static ImuReading Average(IReadOnlyList<AuxiliarySample> samples)
    {
        double[] accel = new double[3], gyro = new double[3];
        foreach (var s in samples)
            for (int k = 0; k < 3; k++)
            {
                accel[k] += (s.GetAccelerationG(k) ?? 0) / samples.Count;
                gyro[k] += (s.GetGyroDegreesPerSecond(k) ?? 0) / samples.Count;
            }
        return new(accel, gyro, samples[^1].TemperatureCelsius);
    }

    private void UpdateImuPanel()
    {
        ImuPanel.Visibility = ImuToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (ImuPanel.Visibility != Visibility.Visible) return;
        ImuReading[] history;
        lock (imu) history = imu.ToArray();
        if (history.Length == 0)
        {
            AccelText.Text = GyroText.Text = "";
            ImuText.Text = sensor is null ? "Connect to see IMU data." : "Waiting for IMU data…";
            foreach (var trace in new[] { AccelX, AccelY, AccelZ, GyroX, GyroY, GyroZ }) trace.Points = null;
            return;
        }
        // Text shows the last 0.1 s; tilt uses the last 0.5 s, so vibration does not make it jitter.
        double[] Mean(Func<ImuReading, double[]> pick, int n) =>
            [.. Enumerable.Range(0, 3).Select(k => history.TakeLast(n).Average(x => pick(x)[k]))];
        double Plot(System.Windows.Shapes.Polyline[] traces, Func<ImuReading, double[]> pick, double minimumScale)
        {
            double range = Math.Max(minimumScale, history.Max(x => pick(x).Max(Math.Abs)));
            for (int k = 0; k < 3; k++)
            {
                var points = new PointCollection(history.Length);
                for (int i = 0; i < history.Length; i++)
                    points.Add(new Point(460.0 * (i + ImuHistory - history.Length) / (ImuHistory - 1), 35 - 34 * pick(history[i])[k] / range));
                traces[k].Points = points;
            }
            return range;
        }
        double accelScale = Plot([AccelX, AccelY, AccelZ], x => x.Accel, 1.2);
        double gyroScale = Plot([GyroX, GyroY, GyroZ], x => x.Gyro, 10);
        double[] a = Mean(x => x.Accel, 10), g = Mean(x => x.Gyro, 10), up = Mean(x => x.Accel, 50);
        double tilt = double.RadiansToDegrees(Math.Acos(Math.Clamp(up[1] / Math.Max(Math.Sqrt(up.Sum(v => v * v)), 1e-9), -1, 1)));
        AccelText.Text = FormattableString.Invariant($"Accel g     X {a[0],6:F3}  Y {a[1],6:F3}  Z {a[2],6:F3}  ±{accelScale:F1}");
        GyroText.Text = FormattableString.Invariant($"Gyro deg/s  X {g[0],6:F1}  Y {g[1],6:F1}  Z {g[2],6:F1}  ±{gyroScale:F0}");
        ImuText.Text = FormattableString.Invariant($"Tilt from upright {tilt:F1}°   |   Temperature {history[^1].Celsius:F1} °C");
    }

    // 2nd and 99.5th percentiles: robust to stray values, while retroreflectors still reach the top of the scale.
    private (double, double) IntensityPercentiles(int count)
    {
        int low = -1, high = -1;
        for (int bin = 0, total = 0; bin < intensityHistogram.Length && high < 0; bin++)
        {
            total += intensityHistogram[bin];
            if (low < 0 && total >= count * 0.02) low = bin;
            if (total >= count * 0.995) high = bin + 1;
        }
        return (Math.Max(1, low * 16), high * 16);
    }

    // Dark gray (t = 0) to white (t = 1); never black, so weak returns stay visible on the black background.
    private static int Gray(double t) => (40 + (int)(215 * Math.Clamp(t, 0, 1))) * 0x010101;

    private static readonly int[] RampColors = [.. Enumerable.Range(0, 1024).Select(i => Ramp(i / 1023.0))];
    private readonly int[] grayByBin = new int[4096];

    private static int RampColor(double t) => RampColors[(int)(Math.Clamp(t, 0, 1) * 1023)];

    // Blue (t = 0) through green to red (t = 1).
    private static int Ramp(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return (int)(255 * t) << 16 | (int)(255 * (1 - Math.Abs(2 * t - 1))) << 8 | (int)(255 * (1 - t));
    }

    private void View_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = Math.Max(1, (int)(Viewport.ActualWidth * scale)), h = Math.Max(1, (int)(Viewport.ActualHeight * scale));
        bitmap = new WriteableBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Bgr32, null);
        pixels = new int[w * h];
        View.Source = bitmap;
    }

    private Point PixelAt(MouseEventArgs e)
    {
        var p = e.GetPosition(Viewport);
        return new(p.X * scale, p.Y * scale);
    }

    private void View_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) { ResetView(); return; }
        dragButton = e.ChangedButton;
        last = PixelAt(e);
        if (bitmap is not null)
        {
            pivot = PointUnder(last);
            pivotAt = CurrentCamera().Project(pivot);
        }
        Viewport.CaptureMouse();
    }

    private void View_MouseMove(object sender, MouseEventArgs e)
    {
        var now = PixelAt(e);
        double dx = now.X - last.X, dy = now.Y - last.Y;
        if (dragButton == MouseButton.Left && bitmap is not null)
        {
            // Half a turn per view width; the side facing the viewer follows the mouse.
            double rate = Math.PI / bitmap.PixelWidth;
            var before = CurrentCamera();
            var offset = pivot - target;
            float right = Vector3.Dot(offset, before.Right), up = Vector3.Dot(offset, before.Up), ahead = Vector3.Dot(offset, before.Ahead);
            yaw += dx * rate;
            pitch = Math.Clamp(pitch + dy * rate, -Math.PI / 2, Math.PI / 2);
            // Keep the pivot at the same place relative to the camera, so it stays put on screen at the same size.
            var after = CurrentCamera();
            target = pivot - after.Right * right - after.Up * up - after.Ahead * ahead;
        }
        else if (dragButton is MouseButton.Right or MouseButton.Middle && bitmap is not null)
        {
            // Move in the view plane at the pivot's depth, so the point grabbed follows the cursor.
            var camera = CurrentCamera();
            double perMetre = camera.Scale(camera.Depth(pivot));
            target -= camera.Right * (float)(dx / perMetre) - camera.Up * (float)(dy / perMetre);
        }
        last = now;
        hover = now;
    }

    private void View_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != dragButton) return;
        dragButton = null;
        Viewport.ReleaseMouseCapture();
    }

    // The view: yaw around the sensor Z axis, then tilt by pitch, looking at the target from
    // Distance away (infinite for an orthographic view). Zoom is device pixels per metre at the target's depth.
    private readonly record struct Camera(Vector3 Target, Vector3 Right, Vector3 Up, Vector3 Ahead, double Zoom, double Distance, double CenterU, double CenterV)
    {
        public const double Near = 0.1; // metres in front of the camera; anything closer is not drawn

        public double Depth(Vector3 p) => Vector3.Dot(p - Target, Ahead); // along the view direction, from the target's depth

        public double Scale(double depth) => Distance + depth < Near ? double.NaN : Zoom / (1 + depth / Distance);

        public (double U, double V) Project(Vector3 p)
        {
            var d = p - Target;
            double s = Scale(Vector3.Dot(d, Ahead));
            return (CenterU + Vector3.Dot(d, Right) * s, CenterV - Vector3.Dot(d, Up) * s);
        }
    }

    private const double FieldOfView = 50 * Math.PI / 180; // vertical, in perspective

    private Camera CurrentCamera()
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double h = bitmap?.PixelHeight ?? 1;
        double distance = PerspectiveToggle.IsChecked == true ? h / 2 / Math.Tan(FieldOfView / 2) / zoom : double.PositiveInfinity;
        return new(target, new((float)cy, (float)-sy, 0), new((float)(sy * sp), (float)(cy * sp), (float)cp), new((float)(sy * cp), (float)(cy * cp), (float)-sp),
            zoom, distance, (bitmap?.PixelWidth ?? 1) / 2.0, h / 2);
    }

    // The front-most point under the cursor; over empty space, the spot at the target's depth.
    private Vector3 PointUnder(Point at)
    {
        if (picked is { } q) return new((float)q.X, (float)q.Y, (float)q.Z);
        var camera = CurrentCamera();
        return target + camera.Right * (float)((at.X - camera.CenterU) / zoom) + camera.Up * (float)((camera.CenterV - at.Y) / zoom);
    }

    private void View_MouseLeave(object sender, MouseEventArgs e) => hover = null;

    // Zoom toward the cursor: the point under it stays in place.
    private void View_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (bitmap is null) return;
        double factor = e.Delta > 0 ? 1.2 : 1 / 1.2;
        // Scale the whole view about the point under the cursor: in perspective the camera moves toward it, never past it.
        var p = PointUnder(PixelAt(e));
        target = p + (target - p) / (float)factor;
        zoom *= factor;
        interactingUntil = Environment.TickCount64 + 300;
    }
}
