using Urg3d;
using Urg3d.Models;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Usage: Auxiliary <host> [seconds=5] [port=10940]");
    Console.WriteLine("Streams gyro (degrees/s), acceleration (g), temperature (C) and raw channel values.");
    return 0;
}
int seconds = 5, port = 10940;
if (args.Length is < 1 or > 3 || (args.Length > 1 && (!int.TryParse(args[1], out seconds) || seconds is < 1 or > 3600)) ||
    (args.Length > 2 && (!int.TryParse(args[2], out port) || port is < 1 or > 65535)))
{
    Console.Error.WriteLine("Usage: Auxiliary <host> [seconds=5] [port=10940]");
    Console.Error.WriteLine("Run with --help for details. In Visual Studio, set the sensor address in the launch profile.");
    return 2;
}
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    await using var sensor = new Urg3dClient();
    await sensor.ConnectAsync(args[0], port, cancellation.Token);
    await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
    await sensor.InitializeAsync(cancellation.Token);
    await sensor.StartAuxiliaryAsync(cancellationToken: cancellation.Token);
    int count = 0;
    using var duration = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
    duration.CancelAfter(TimeSpan.FromSeconds(seconds));
    try
    {
        await foreach (var data in sensor.ReadDataAsync(duration.Token))
        {
            if (data is AuxiliaryBatch batch)
                foreach (var s in batch.Samples)
                {
                    if (count % 1000 == 0) Console.WriteLine(FormattableString.Invariant(
                        $"{s.TimestampMs} ms: gyro XYZ=({s.GetGyroDegreesPerSecond(0):F3}, {s.GetGyroDegreesPerSecond(1):F3}, {s.GetGyroDegreesPerSecond(2):F3}) deg/s; accel XYZ=({s.GetAccelerationG(0):F3}, {s.GetAccelerationG(1):F3}, {s.GetAccelerationG(2):F3}) g; temperature={s.TemperatureCelsius:F2} C"));
                    count++;
                }
            else if (data is SensorNotification n) Console.Error.WriteLine($"Notification {n.Status}: {n.Message.Trim()}");
        }
    }
    catch (OperationCanceledException) when (duration.IsCancellationRequested) { }
    finally { await sensor.StopAsync(); }
    Console.WriteLine($"Stopped after {count} samples.");
    return cancellation.IsCancellationRequested ? 130 : count > 0 ? 0 : 1;
}
catch (OperationCanceledException) { return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
