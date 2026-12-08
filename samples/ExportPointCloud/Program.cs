using Urg3d;

const string Usage = "Usage: ExportPointCloud <host> <horizontal 1-20> <vertical 1-10> <new-output.ply | new-output.pcd>...";
if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine(Usage);
    Console.WriteLine("Sets the interlace, captures one complete frame of range and intensity, restores the original interlace, and writes the frame");
    Console.WriteLine("to each output as binary PLY or PCD (by extension): x, y, z and range in metres, intensity, echo index and a color by range.");
    Console.WriteLine("Open the files in CloudCompare, MeshLab, Open3D or PCL. Existing files are never overwritten.");
    return 0;
}
if (args.Length < 4 || !int.TryParse(args[1], out int h) || !int.TryParse(args[2], out int v) || h is < 1 or > 20 || v is < 1 or > 10 ||
    !args[3..].All(PointCloudWriter.IsSupported))
{
    Console.Error.WriteLine(Usage);
    Console.Error.WriteLine("Run with --help for details. In Visual Studio, set the sensor address in the launch profile.");
    return 2;
}
if (args[3..].FirstOrDefault(File.Exists) is { } existing)
{
    Console.Error.WriteLine($"{existing} already exists; choose a new file name.");
    return 2;
}
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    await using var sensor = new Urg3dClient();
    await sensor.ConnectAsync(args[0], cancellationToken: cancellation.Token);
    var info = await sensor.GetSensorInfoAsync(cancellation.Token);
    await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
    await sensor.InitializeAsync(cancellation.Token);
    var original = await sensor.GetInterlaceAsync(cancellation.Token);
    Urg3d.Models.MeasurementFrame? frame = null;
    try
    {
        await sensor.SetInterlaceAsync(h, v, cancellation.Token);
        Console.WriteLine($"Capturing one frame at {h} x {v}; this takes about {h * v * 0.05 * 2:0.#} s.");
        await sensor.StartAsync(cancellationToken: cancellation.Token);
        await foreach (var f in sensor.ReadFramesAsync(cancellation.Token))
            if (f.IsComplete) { frame = f; break; } // the first frame usually starts part-way through
    }
    finally
    {
        try
        {
            await sensor.StopAsync();
            await sensor.SetInterlaceAsync(original.Horizontal, original.Vertical);
        }
        catch (Exception ex) { Console.Error.WriteLine($"Could not restore the original settings ({original}): {ex.Message}"); }
    }
    if (frame is null) return 1;
    // The serial number is left out, so the files can be shared.
    string comment = $"{info.Product} firmware {info.FirmwareVersion}, interlace {h}x{v}, frame {frame.FrameNumber}, {frame.Lines.Count} lines, captured {DateTime.Now:yyyy-MM-dd HH:mm}";
    foreach (string output in args[3..])
    {
        PointCloudWriter.Write(output, frame, comment);
        Console.WriteLine($"Wrote {frame.Lines.Sum(l => l.Points.Count(p => p.RangeM > 0))} points to {Path.GetFullPath(output)}.");
    }
    return 0;
}
catch (OperationCanceledException) { return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
