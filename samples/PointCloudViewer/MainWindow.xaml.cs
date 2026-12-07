using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    private CancellationTokenSource? reading;
    private Task reader = Task.CompletedTask;
    private double yaw, pitch, zoom, panX, panY;
    private MouseButton? dragButton;
    private Point last;
    private Point? hover;
    private double colorMin, colorMax = 1; // height/intensity scale, taken from all points held in the previous redraw
    private static readonly Brush RampBrush = new LinearGradientBrush(new GradientStopCollection
        { new(Color.FromRgb(0, 0, 255), 0), new(Color.FromRgb(127, 255, 127), 0.5), new(Color.FromRgb(255, 0, 0), 1) }, 0);
    private static readonly Brush GrayBrush = new LinearGradientBrush(Color.FromRgb(40, 40, 40), Colors.White, 0);
    // One averaged IMU reading per auxiliary packet, newest last.
    private readonly Queue<(double[] Accel, double[] Gyro, double? Celsius)> imu = new();
    private const int ImuHistory = 500; // about 5 s at the YVT-35LX rate of 100 packets/s
    private readonly int[] intensityHistogram = new int[4096]; // 16-count bins over the 16-bit intensity range
    private long received, shown;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private bool closeRequested;

    public MainWindow()
    {
        InitializeComponent();
        for (int i = 1; i <= 20; i++) Horizontal.Items.Add(i);
        for (int i = 1; i <= 10; i++) Vertical.Items.Add(i);
        Loaded += (_, _) => ResetView();
        UpdateImuPanel();
        new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Render(), Dispatcher).Start();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await Busy(sensor is null ? ConnectAsync : DisconnectAsync);

    private async void Apply_Click(object sender, RoutedEventArgs e) => await Busy(async () =>
    {
        await StopReadingAsync();
        await sensor!.SetInterlaceAsync((int)(Horizontal.SelectedItem ?? 1), (int)(Vertical.SelectedItem ?? 1), lifetime.Token);
        await StartReadingAsync();
    });

    private async void Imu_Click(object sender, RoutedEventArgs e)
    {
        if (sensor is not null) await Busy(async () => { await StopReadingAsync(); await StartReadingAsync(); });
        else UpdateImuPanel();
    }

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
            if (original is not null && await client.GetInterlaceAsync() != original)
                await client.SetInterlaceAsync(original.Horizontal, original.Vertical);
        }
        finally
        {
            await client.DisposeAsync();
            original = null;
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
        try { await DisconnectAsync(); }
        finally { Status.Text = $"Stream stopped: {error.Message}"; }
    });

    private async Task Busy(Func<Task> action)
    {
        ConnectButton.IsEnabled = ApplyButton.IsEnabled = ImuToggle.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (!closeRequested) { Status.Text = ex.Message; }
        catch { }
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
        zoom = 60 * scale; // device pixels per metre
        panX = panY = 0;
    }

    private void Render()
    {
        if (bitmap is null) return;
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        Array.Clear(pixels);
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double centerU = w / 2.0 + panX, centerV = h / 2.0 + panY;

        // Orthographic view: yaw around the sensor Z axis, then tilt by pitch. Returns device-pixel coordinates.
        (double U, double V) Project(double x, double y, double z)
            => (centerU + (x * cy - y * sy) * zoom, centerV - ((x * sy + y * cy) * sp + z * cp) * zoom);

        void Plot(double u, double v, int color, int size)
        {
            int x = (int)u - size / 2, y = (int)v - size / 2;
            if (x < 0 || y < 0 || x + size > w || y + size > h) return;
            for (int dy = 0; dy < size; dy++)
                for (int dx = 0; dx < size; dx++) pixels[(y + dy) * w + x + dx] = color;
        }

        void Line((double U, double V) a, (double U, double V) b, int color, int size)
        {
            int steps = (int)Math.Min(4 * (w + h), Math.Max(Math.Abs(b.U - a.U), Math.Abs(b.V - a.V))) + 1;
            for (int i = 0; i <= steps; i++) Plot(a.U + (b.U - a.U) * i / steps, a.V + (b.V - a.V) * i / steps, color, size);
        }

        // 1 m grid on the sensor's XY plane (z = 0), then X/Y/Z axes 1 m long from the sensor origin.
        for (int i = -10; i <= 10; i++)
        {
            int color = i == 0 ? 0x505050 : 0x282828;
            Line(Project(i, -10, 0), Project(i, 10, 0), color, 1);
            Line(Project(-10, i, 0), Project(10, i, 0), color, 1);
        }
        var origin = Project(0, 0, 0);
        void Axis(System.Windows.Controls.TextBlock label, (double U, double V) end, int color)
        {
            Line(origin, end, color, 2);
            System.Windows.Controls.Canvas.SetLeft(label, end.U / scale + 3);
            System.Windows.Controls.Canvas.SetTop(label, end.V / scale - 9);
        }
        Axis(LabelX, Project(1, 0, 0), 0xFF5050);
        Axis(LabelY, Project(0, 1, 0), 0x50FF50);
        Axis(LabelZ, Project(0, 0, 1), 0x5080FF);

        int count = 0, mode = ColorBy.SelectedIndex; // 0 range, 1 height, 2 intensity
        double low = colorMin, span = Math.Max(colorMax - colorMin, 1e-6), nextMin = double.MaxValue, nextMax = double.MinValue;
        // Intensity spans more than a decade (dark surfaces to retroreflectors), so it is shown on a log scale.
        double logLow = Math.Log(Math.Max(colorMin, 1)), logSpan = Math.Max(Math.Log(Math.Max(colorMax, 1)) - logLow, 1e-6);
        Array.Clear(intensityHistogram);
        MeasurementPoint? nearest = null;
        (double U, double V) nearestAt = default;
        double radius = 6 * 6 * scale * scale, best = double.MaxValue; // pick the front-most point within 6 units of the cursor
        lock (lines)
        {
            foreach (var points in lines.Values)
                foreach (var p in points)
                {
                    var at = Project(p.X, p.Y, p.Z);
                    double value = mode == 1 ? p.Z : mode == 2 ? p.Intensity ?? 0 : p.RangeM;
                    nextMin = Math.Min(nextMin, value);
                    nextMax = Math.Max(nextMax, value);
                    if (mode == 2) intensityHistogram[(int)value >> 4]++;
                    int color = mode switch { 1 => Ramp((value - low) / span), 2 => Gray((Math.Log(Math.Max(value, 1)) - logLow) / logSpan), _ => Ramp(value / 10) };
                    Plot(at.U, at.V, color, 2);
                    count++;
                    if (hover is { } m && dragButton is null)
                    {
                        double d = (at.U - m.X) * (at.U - m.X) + (at.V - m.Y) * (at.V - m.Y);
                        double depth = (p.X * sy + p.Y * cy) * cp - p.Z * sp; // distance into the screen
                        if (d < radius && depth < best) { best = depth; nearest = p; nearestAt = at; }
                    }
                }
            if (count > 0) (colorMin, colorMax) = mode == 2 ? IntensityPercentiles(count) : (nextMin, nextMax);
            (LegendLow.Text, LegendHigh.Text, Legend.Fill, LegendNote.Text) = mode switch
            {
                _ when count == 0 => ("", "", (Brush?)null, ""),
                1 => (FormattableString.Invariant($"{colorMin:F2} m"), FormattableString.Invariant($"{colorMax:F2} m"), RampBrush, "height, lowest to highest point"),
                2 => (colorMin.ToString("N0"), colorMax.ToString("N0"), GrayBrush, "intensity, log scale, 2nd to 99.5th percentile"),
                _ => ("0 m", "10 m", RampBrush, "range"),
            };
            if (sensor is not null)
                Stats.Text = $"{count:N0} points  |  {(received - shown) / clock.Elapsed.TotalSeconds:N0} lines/s";
            shown = received;
            clock.Restart();
        }
        if (nearest is { } q)
        {
            Plot(nearestAt.U, nearestAt.V, 0xFFFFFF, 6);
            Pointer.Text = FormattableString.Invariant(
                $"X {q.X:F3} m   Y {q.Y:F3} m   Z {q.Z:F3} m   |   range {q.RangeM:F3} m   horizontal {q.HorizontalRad * 180 / Math.PI:F2}°   vertical {q.VerticalRad * 180 / Math.PI:F2}°   intensity {q.Intensity}");
        }
        else Pointer.Text = "Hover over a point to see its coordinates.";
        bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
        UpdateImuPanel();
    }

    // The IMU samples at 1 kHz and vibrates with the scanning head, so each packet is averaged into one reading.
    private static (double[], double[], double?) Average(IReadOnlyList<AuxiliarySample> samples)
    {
        double[] accel = new double[3], gyro = new double[3];
        foreach (var s in samples)
            for (int k = 0; k < 3; k++)
            {
                accel[k] += (s.GetAccelerationG(k) ?? 0) / samples.Count;
                gyro[k] += (s.GetGyroDegreesPerSecond(k) ?? 0) / samples.Count;
            }
        return (accel, gyro, samples[^1].TemperatureCelsius);
    }

    private void UpdateImuPanel()
    {
        ImuPanel.Visibility = ImuToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        (double[] Accel, double[] Gyro, double? Celsius)[] history;
        lock (imu) history = imu.ToArray();
        if (ImuPanel.Visibility != Visibility.Visible) return;
        if (history.Length == 0)
        {
            AccelText.Text = GyroText.Text = "";
            ImuText.Text = sensor is null ? "Connect to see IMU data." : "Waiting for IMU data…";
            foreach (var trace in new[] { AccelX, AccelY, AccelZ, GyroX, GyroY, GyroZ }) trace.Points = null;
            return;
        }
        // Text shows the last 0.1 s; tilt uses the last 0.5 s, so vibration does not make it jitter.
        double[] Mean(Func<(double[] Accel, double[] Gyro, double? Celsius), double[]> pick, int n) =>
            [.. Enumerable.Range(0, 3).Select(k => history.TakeLast(n).Average(x => pick(x)[k]))];
        double Plot(System.Windows.Shapes.Polyline[] traces, Func<(double[] Accel, double[] Gyro, double? Celsius), double[]> pick, double minimumScale)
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
        double tilt = Math.Acos(Math.Clamp(up[1] / Math.Max(Math.Sqrt(up.Sum(v => v * v)), 1e-9), -1, 1)) * 180 / Math.PI;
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
        Viewport.CaptureMouse();
    }

    private void View_MouseMove(object sender, MouseEventArgs e)
    {
        var now = PixelAt(e);
        double dx = now.X - last.X, dy = now.Y - last.Y;
        if (dragButton == MouseButton.Left)
        {
            yaw -= dx / scale * 0.01;
            pitch = Math.Clamp(pitch + dy / scale * 0.01, -Math.PI / 2, Math.PI / 2);
        }
        else if (dragButton is MouseButton.Right or MouseButton.Middle) { panX += dx; panY += dy; }
        last = now;
        hover = now;
    }

    private void View_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != dragButton) return;
        dragButton = null;
        Viewport.ReleaseMouseCapture();
    }

    private void View_MouseLeave(object sender, MouseEventArgs e) => hover = null;

    // Zoom about the cursor: the point under it stays in place.
    private void View_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (bitmap is null) return;
        double factor = e.Delta > 0 ? 1.2 : 1 / 1.2;
        var m = PixelAt(e);
        double cu = bitmap.PixelWidth / 2.0, cv = bitmap.PixelHeight / 2.0;
        panX = m.X - cu - (m.X - cu - panX) * factor;
        panY = m.Y - cv - (m.Y - cv - panY) * factor;
        zoom *= factor;
    }
}
