using Urg3d;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("SensorInfo — query identification for YVT-35LX-F0/FK using VSSP.");
    Console.WriteLine("Usage: SensorInfo <host> [port=10940]");
    Console.WriteLine("Example: dotnet run --project samples/SensorInfo -- 192.168.0.10 10940");
    Console.WriteLine("Use your sensor's configured address. Ctrl+C cancels the query.");
    Console.WriteLine("Sends VER only; does not start scanning or change sensor settings.");
    return 0;
}

int port = 10940;
if (args.Length is < 1 or > 2 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith('-') ||
    (args.Length == 2 && (!int.TryParse(args[1], out port) || port is < 1 or > 65535)))
{
    Console.Error.WriteLine("Usage: SensorInfo <host> [port=10940]");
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
    Console.WriteLine($"Vendor:   {info.Vendor}");
    Console.WriteLine($"Product:  {info.Product}");
    Console.WriteLine($"Serial:   {info.SerialNumber}");
    Console.WriteLine($"Firmware: {info.FirmwareVersion}");
    Console.WriteLine($"Protocol: {info.ProtocolVersion}");
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
