using Urg3d;
using Urg3d.Models;

const string Usage = "Usage: InterlaceFrames <host> <horizontal 1..20> <vertical 1..10> [frames=3] [port=10940]";
if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine(Usage);
    Console.WriteLine("Temporarily changes interlace, reads complete frames, then restores original settings.");
    return 0;
}
int frames = 3, port = 10940;
if (args.Length is < 3 or > 5 || !int.TryParse(args[1], out int h) || h is < 1 or > 20 ||
    !int.TryParse(args[2], out int v) || v is < 1 or > 10 ||
    (args.Length > 3 && (!int.TryParse(args[3], out frames) || frames is < 1 or > 100)) ||
    (args.Length > 4 && (!int.TryParse(args[4], out port) || port is < 1 or > 65535)))
{
    Console.Error.WriteLine(Usage);
    Console.Error.WriteLine("Run with --help for details. In Visual Studio, set the sensor address in the launch profile.");
    return 2;
}
using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    await using var sensor = new Urg3dClient();
    await sensor.ConnectAsync(args[0], port, cancellation.Token);
    await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
    await sensor.InitializeAsync(cancellation.Token);
    var original = await sensor.GetInterlaceAsync(cancellation.Token);
    bool restored = false;
    Console.WriteLine($"Original settings: {original}");
    try
    {
        await sensor.SetInterlaceAsync(h, v, cancellation.Token);
        await sensor.StartAsync(MeasurementMode.Distance, cancellationToken: cancellation.Token);
        int count = 0;
        await foreach (var frame in sensor.ReadFramesAsync(cancellation.Token))
        {
            Console.WriteLine($"Frame {frame.FrameNumber}: {frame.Lines.Count} lines, {frame.Lines.Sum(x => x.Points.Count)} echoes; complete={frame.IsComplete}");
            if (frame.IsComplete && ++count == frames) break;
        }
    }
    finally
    {
        // A failure here must not hide the error that ended the run, such as a rejected setting.
        try
        {
            await sensor.StopAsync();
            await sensor.SetInterlaceAsync(original.Horizontal, original.Vertical);
            Console.WriteLine($"Restored settings: {await sensor.GetInterlaceAsync()}");
            restored = true;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Could not restore the original settings ({original}): {ex.Message}"); }
    }
    return restored ? 0 : 1;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
