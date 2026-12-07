using Urg3d;
using Urg3d.Models;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Usage: StreamPoints <host> [seconds=5] [port=10940]");
    Console.WriteLine("Initializes calibration, streams distance/intensity and auxiliary data, then stops.");
    return 0;
}
int seconds = 5, port = 10940;
if (args.Length is < 1 or > 3 || (args.Length > 1 && (!int.TryParse(args[1], out seconds) || seconds is < 1 or > 3600)) ||
    (args.Length > 2 && (!int.TryParse(args[2], out port) || port is < 1 or > 65535)))
{
    Console.Error.WriteLine("Usage: StreamPoints <host> [seconds=5] [port=10940]");
    Console.Error.WriteLine("Run with --help for details. In Visual Studio, set the sensor address in the launch profile.");
    return 2;
}
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    await using var sensor = new Urg3dClient();
    await sensor.ConnectAsync(args[0], port, cancellation.Token);
    var info = await sensor.GetSensorInfoAsync(cancellation.Token);
    Console.WriteLine($"{info.Product}, firmware {info.FirmwareVersion}, protocol {info.ProtocolVersion}");
    await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
    await sensor.InitializeAsync(cancellation.Token);
    Console.WriteLine($"Interlace: {await sensor.GetInterlaceAsync(cancellation.Token)}");
    await sensor.StartAsync(includeAuxiliary: true, cancellationToken: cancellation.Token);
    int lines = 0, points = 0, auxiliary = 0;
    using var duration = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
    duration.CancelAfter(TimeSpan.FromSeconds(seconds));
    try
    {
        await foreach (var data in sensor.ReadDataAsync(duration.Token))
        {
            if (data is MeasurementLine line)
            {
                lines++; points += line.Points.Count;
                if (lines == 1 || lines % 720 == 0)
                {
                    Console.WriteLine($"Frame {line.FrameNumber}, field {line.HorizontalField}/{line.VerticalField}, line {line.LineNumber}: {line.Points.Count} echoes, status {line.Status}");
                    if (line.Points.Count > 0) Console.WriteLine(line.Points[0]);
                }
            }
            else if (data is AuxiliaryBatch batch) auxiliary += batch.Samples.Count;
            else if (data is SensorNotification note) Console.Error.WriteLine($"Sensor notification {note.Status}: {note.Message.Trim()}");
        }
    }
    catch (OperationCanceledException) when (duration.IsCancellationRequested) { }
    finally { await sensor.StopAsync(); }
    Console.WriteLine($"Stopped. {lines} lines, {points} points, {auxiliary} auxiliary samples.");
    return cancellation.IsCancellationRequested ? 130 : lines > 0 ? 0 : 1;
}
catch (OperationCanceledException) { return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
