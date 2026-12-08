# URG3D for .NET

Managed C# connectivity targeting Hokuyo YVT-35LX-F0 and YVT-35LX-FK sensors using VSSP 2.1. Targets .NET 10. No native library or runtime package dependencies.

## Development preview

This package implements sensor identification, VSSP 2.1 initialization, range/intensity streaming with XYZ conversion, frame assembly, interlace control, auxiliary data, and recording and replay of sensor sessions (select it with the address, for example `192.168.0.10?record=D:\runs` or `file:D:\runs\site-a.urg3d`). It has been tested on a YVT-35LX-FK running firmware 443 and protocol 2.1; YVT-35LX-F0 has not yet been tested.

## Usage

```csharp
using Urg3d;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
await using var sensor = new Urg3dClient();
await sensor.ConnectAsync("192.168.0.10", cancellationToken: cancellation.Token);
var info = await sensor.GetSensorInfoAsync(cancellation.Token);
Console.WriteLine(info.Product);

await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
await sensor.InitializeAsync(cancellation.Token);
await sensor.StartAsync(cancellationToken: cancellation.Token);
await foreach (var line in sensor.ReadLinesAsync(cancellation.Token))
    foreach (var point in line.Points)
        Console.WriteLine($"{point.X:F3} {point.Y:F3} {point.Z:F3} {point.Intensity}");
```

Replace the address with your sensor's configured IP. The default port is 10940. Connecting and the information query do not start scanning or change settings. Ending enumeration, cancelling or disposing stops acquisition. The operation timeout defaults to five seconds. A cancelled or timed-out command closes the connection; reconnect explicitly before retrying. A command the sensor refuses throws `Urg3dSensorException` and leaves the connection open. Use await using to close the connection reliably.

Interlace trades refresh rate for detail: from about 2,700 points every 0.05 s at 1×1 to about 536,000 points every 10 s at 20×10 (`SetInterlaceAsync`). See [point density and interlace](https://anjinkristou.github.io/urg3d_library_cs/docs/INTERLACE.html) for measurements and screenshots.

Guides, the API reference and a demo recording for trying the library without a sensor: [documentation site](https://anjinkristou.github.io/urg3d_library_cs/).

The source distribution includes SensorInfo, StreamPoints, RecordCsv, Auxiliary, InterlaceFrames and PointCloudViewer (WPF) samples, an API guide, troubleshooting and compatibility documentation. XML documentation is included for IntelliSense. Retain the included LICENSE and THIRD-PARTY-NOTICES.md when redistributing.
