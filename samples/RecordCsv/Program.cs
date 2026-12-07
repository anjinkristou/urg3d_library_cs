using System.Globalization;
using Urg3d;
using Urg3d.Models;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Usage: RecordCsv <host> <new-output.csv | output-folder> [seconds=5] [port=10940]");
    Console.WriteLine("Records all range/intensity echoes in metres. A folder gets a timestamped file name. Existing files are never overwritten.");
    return 0;
}
int seconds = 5, port = 10940;
if (args.Length is < 2 or > 4 || (args.Length > 2 && (!int.TryParse(args[2], out seconds) || seconds is < 1 or > 3600)) ||
    (args.Length > 3 && (!int.TryParse(args[3], out port) || port is < 1 or > 65535)))
{
    Console.Error.WriteLine("Usage: RecordCsv <host> <new-output.csv | output-folder> [seconds=5] [port=10940]");
    Console.Error.WriteLine("Run with --help for details. In Visual Studio, set the sensor address in the launch profile.");
    return 2;
}
string output = Directory.Exists(args[1]) ? Path.Combine(args[1], $"scan-{DateTime.Now:yyyyMMdd-HHmmss}.csv") : args[1];
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    await using var sensor = new Urg3dClient();
    await sensor.ConnectAsync(args[0], port, cancellation.Token);
    await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
    await sensor.InitializeAsync(cancellation.Token);
    await using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    await using var writer = new StreamWriter(file);
    await writer.WriteLineAsync("timestamp_ms,tail_timestamp_ms,frame,horizontal_field,vertical_field,line,spot,echo,range_m,horizontal_rad,vertical_rad,x_m,y_m,z_m,intensity,status");
    await sensor.StartAsync(cancellationToken: cancellation.Token);
    long rows = 0;
    using var duration = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
    duration.CancelAfter(TimeSpan.FromSeconds(seconds));
    try
    {
        await foreach (var line in sensor.ReadLinesAsync(duration.Token))
            foreach (var p in line.Points)
            {
                await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{line.HeadTimestampMs},{line.TailTimestampMs},{line.FrameNumber},{line.HorizontalField},{line.VerticalField},{line.LineNumber},{p.SpotIndex},{p.EchoIndex},{p.RangeM:R},{p.HorizontalRad:R},{p.VerticalRad:R},{p.X:R},{p.Y:R},{p.Z:R},{p.Intensity},{line.Status}"));
                rows++;
            }
    }
    catch (OperationCanceledException) when (duration.IsCancellationRequested) { }
    finally { await sensor.StopAsync(); }
    Console.WriteLine($"Recorded {rows} echoes to {Path.GetFullPath(output)}.");
    return cancellation.IsCancellationRequested ? 130 : rows > 0 ? 0 : 1;
}
catch (OperationCanceledException) { return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
