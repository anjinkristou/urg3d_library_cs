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
    private const int W = 1024, H = 768;
    private readonly WriteableBitmap bitmap = new(W, H, 96, 96, PixelFormats.Bgr32, null);
    private readonly int[] pixels = new int[W * H];
    // Latest points for each (horizontal field, vertical field, line), so high interlace settings still update smoothly.
    private readonly Dictionary<(int, int, int), MeasurementPoint[]> lines = new();
    private readonly CancellationTokenSource lifetime = new();
    private Urg3dClient? sensor;
    private InterlaceSettings? original;
    private CancellationTokenSource? reading;
    private Task reader = Task.CompletedTask;
    private double yaw = Math.PI / 2, pitch = 0.3, zoom = 60;
    private Point? drag;
    private long received, shown;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private bool closeRequested;

    public MainWindow()
    {
        InitializeComponent();
        View.Source = bitmap;
        for (int i = 1; i <= 20; i++) Horizontal.Items.Add(i);
        for (int i = 1; i <= 10; i++) Vertical.Items.Add(i);
        new DispatcherTimer(TimeSpan.FromMilliseconds(66), DispatcherPriority.Render, (_, _) => Render(), Dispatcher).Start();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await Busy(sensor is null ? ConnectAsync : DisconnectAsync);

    private async void Apply_Click(object sender, RoutedEventArgs e) => await Busy(async () =>
    {
        await StopReadingAsync();
        await sensor!.SetInterlaceAsync((int)(Horizontal.SelectedItem ?? 1), (int)(Vertical.SelectedItem ?? 1), lifetime.Token);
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
        var client = sensor!;
        await client.StartAsync(cancellationToken: lifetime.Token);
        reading = new CancellationTokenSource();
        var token = reading.Token;
        // Read off the UI thread: a UI stall must never back up the sensor queue.
        reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var line in client.ReadLinesAsync(token))
                    lock (lines) { lines[(line.HorizontalField, line.VerticalField, line.LineNumber)] = line.Points.ToArray(); received++; }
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
        ConnectButton.IsEnabled = ApplyButton.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (!closeRequested) { Status.Text = ex.Message; }
        catch { }
        finally
        {
            ConnectButton.IsEnabled = true;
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

    private void Render()
    {
        Array.Clear(pixels);
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        int count = 0;
        lock (lines)
        {
            foreach (var points in lines.Values)
                foreach (var p in points)
                {
                    // Orthographic view: yaw around the sensor Z axis, then tilt by pitch.
                    double x = p.X * cy - p.Y * sy, depth = p.X * sy + p.Y * cy, up = depth * sp + p.Z * cp;
                    int u = (int)(W / 2 + x * zoom), v = (int)(H / 2 - up * zoom);
                    if ((uint)u >= W - 1 || (uint)v >= H - 1) continue;
                    int i = v * W + u, color = RangeColor(p.RangeM);
                    pixels[i] = pixels[i + 1] = pixels[i + W] = pixels[i + W + 1] = color;
                    count++;
                }
            if (sensor is not null)
                Stats.Text = $"{count:N0} points  |  {(received - shown) / clock.Elapsed.TotalSeconds:N0} lines/s  |  Drag to rotate, mouse wheel to zoom.";
            shown = received;
            clock.Restart();
        }
        bitmap.WritePixels(new Int32Rect(0, 0, W, H), pixels, W * 4, 0);
    }

    // Blue (near) to red (10 m and beyond).
    private static int RangeColor(double range)
    {
        double t = Math.Clamp(range / 10, 0, 1);
        return (int)(255 * t) << 16 | (int)(255 * (1 - Math.Abs(2 * t - 1))) << 8 | (int)(255 * (1 - t));
    }

    private void View_MouseDown(object sender, MouseButtonEventArgs e) { drag = e.GetPosition(this); ((UIElement)sender).CaptureMouse(); }
    private void View_MouseUp(object sender, MouseButtonEventArgs e) { drag = null; ((UIElement)sender).ReleaseMouseCapture(); }
    private void View_MouseWheel(object sender, MouseWheelEventArgs e) => zoom *= e.Delta > 0 ? 1.15 : 1 / 1.15;

    private void View_MouseMove(object sender, MouseEventArgs e)
    {
        if (drag is not { } start) return;
        var now = e.GetPosition(this);
        yaw -= (now.X - start.X) * 0.01;
        pitch = Math.Clamp(pitch + (now.Y - start.Y) * 0.01, -1.5, 1.5);
        drag = now;
    }
}
