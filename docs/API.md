# API guide

[Documentation home](../README.md) · [Source](../src/Urg3d/Urg3dClient.cs)

## Connection lifecycle

Create one `Urg3dClient` per sensor connection and dispose it with `await using`.

| Member | Behavior |
| --- | --- |
| `Urg3dClient(TimeSpan? operationTimeout = null)` | Defaults to five seconds; requires a positive duration within the supported timer range. |
| `ConnectAsync(host, port = 10940, cancellationToken)` | Opens TCP. Does not initialize measurement tables or start/stop acquisition. Rejects a second connection while connected. |
| `GetSensorInfoAsync(cancellationToken)` | Sends `VER`, returning an immutable `SensorInfo`. Requires an open connection. |
| `WaitUntilReadyAsync(maximumWait = 90 s, cancellationToken)` | Polls `GET:stat` until range and auxiliary acquisition report ready (sensor warm-up). |
| `InitializeAsync(cancellationToken)` | Stops any acquisition, checks for a YVT-35LX reporting protocol 2.1 or 2.2, and loads interlace and angle tables. Required before starting. Settings are not changed. |
| `GetInterlaceAsync` / `SetInterlaceAsync(horizontal, vertical)` | Reads or changes motor (1–20) and REM (1–10) interlace while stopped; setting reloads calibration. Changes persist on the sensor. |
| `StartAsync(mode, includeAuxiliary, queueCapacity = 512)` | Starts `ro` (distance) or `ri` (distance and intensity) acquisition, optionally with auxiliary data. |
| `StartAuxiliaryAsync(queueCapacity = 512)` | Starts auxiliary-only acquisition. |
| `ReadDataAsync` | Yields `MeasurementLine`, `AuxiliaryBatch` and `SensorNotification` items. |
| `ReadLinesAsync` | Yields range lines only. Recoverable sensor notifications are skipped; use `ReadDataAsync` to observe them. |
| `ReadFramesAsync` | Yields `MeasurementFrame` values assembled from lines, with `IsComplete` reporting missing or duplicate lines. |
| `StopAsync(cancellationToken)` | Stops acquisition; already queued packets can still be read. |
| `SendCommandAsync(command)` | Sends one raw ASCII command while stopped and returns its `CommandResponse`. `DAT` commands are rejected; commands other than `GET`/`VER` require `InitializeAsync` again. |
| `RestartAsync(cancellationToken)` | Sends `RST` and closes the connection. The sensor can still accept connections for a moment before it resets; wait a few seconds, reconnect, then call `WaitUntilReadyAsync`. |
| `DisconnectAsync(cancellationToken)` | Stops acquisition where possible and closes TCP; the instance can reconnect. Repeated calls are harmless. |
| `DisposeAsync()` | Stops acquisition where possible, closes TCP and permanently ends use of the client. Repeated disposal is harmless. |

Calls are serialized per client. The operation timeout starts after acquiring the client lock; cancellation also applies while waiting for the lock. Disconnect and disposal wait for an active operation to complete, cancel or time out. They do not interrupt it.

Cancelling a queued request does not disconnect an active request. Cancellation, timeout, sensor errors or parsing failures during an active command close the connection so a partial read or late reply cannot affect the next request. A stream timeout (no packet within the operation timeout while reading measurements) also closes it. Later calls then throw `InvalidOperationException` with the original failure as its inner exception. Reconnect explicitly before retrying. There is no automatic retry or reconnect policy.

## Streaming measurements

```csharp
await sensor.WaitUntilReadyAsync(cancellationToken: cancellation.Token);
await sensor.InitializeAsync(cancellation.Token);
await sensor.StartAsync(MeasurementMode.DistanceAndIntensity, cancellationToken: cancellation.Token);
await foreach (var line in sensor.ReadLinesAsync(cancellation.Token))
{
    foreach (var p in line.Points)
        Console.WriteLine($"{line.FrameNumber} {line.LineNumber} {p.X:F3} {p.Y:F3} {p.Z:F3} {p.Intensity}");
}
```

Only one enumerator can read at a time. Breaking out of `await foreach`, cancelling its token or disposing the client stops acquisition. Each read waits at most the operation timeout for the next packet, then raises `TimeoutException`. Packets are buffered in a bounded queue; if the consumer falls behind, the session fails with `IOException` instead of silently dropping data. Commands other than `GetSensorInfoAsync` and `GetInterlaceAsync` require acquisition to be stopped first.

`MeasurementLine` keeps the raw status, head/tail sensor timestamps (milliseconds; they wrap and can reset under PPS), frame counter, horizontal and vertical field, line number and every echo. Each `MeasurementPoint` gives spot and echo index, range in metres, horizontal and vertical angle in radians, XYZ in metres using the upstream axes, and intensity (null for distance-only mode). `AuxiliarySample` keeps raw channel values keyed by VSSP bit number, with helpers for gyro (degrees/s), acceleration (g) and temperature (°C). Auxiliary scaling follows the reference library; values have not yet been compared with it.

`FrameAssembler` can also be used directly with lines from `ReadLinesAsync`. The first frame of a session is usually incomplete because acquisition starts mid-frame.

## Sensor information

`Urg3d.Models.SensorInfo` contains five reported strings: `Vendor`, `Product`, `SerialNumber`, `FirmwareVersion`, and `ProtocolVersion`. Line endings are removed. Missing or empty required fields raise `Urg3dProtocolException`. Firmware and protocol values are not interpreted as compatibility guarantees.

## Handle cancellation and errors

```csharp
using Urg3d;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await using var sensor = new Urg3dClient(TimeSpan.FromSeconds(5));
try
{
    await sensor.ConnectAsync("192.168.0.10", cancellationToken: cancellation.Token);
    var info = await sensor.GetSensorInfoAsync(cancellation.Token);
    Console.WriteLine(info.Product);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("The caller cancelled the operation.");
}
catch (TimeoutException ex)
{
    Console.Error.WriteLine(ex.Message);
}
catch (Urg3dSensorException ex)
{
    Console.Error.WriteLine($"Sensor error: {ex.PacketType}, status {ex.Status}");
}
catch (IOException ex)
{
    Console.Error.WriteLine($"Connection or protocol failure: {ex.Message}");
}
catch (System.Net.Sockets.SocketException ex)
{
    Console.Error.WriteLine($"TCP connection failed: {ex.Message}");
}
```

Use your sensor's address. Protocol exceptions and premature stream termination are `IOException` subclasses. Invalid arguments, querying before connecting, starting before initializing, connecting twice and use after disposal are programming errors; fix the call sequence rather than retrying them.

## Desktop applications

Use `await` in WPF/WinForms event handlers; avoid `.Wait()` and `.Result`. Pass a cancellation token owned by the screen or operation. Dispose the client when the application no longer needs the connection. Read measurements on a background task and hand frames to the UI; do not update UI controls for every line.

## Wire behavior

The implementation recognizes `ERR` and `_er` as sensor error packets and preserves their status. During acquisition, `0xx` notifications are delivered as `SensorNotification`; outside acquisition, including right after connecting and while stopping, they are dropped. Other errors close the session. A YVT-35LX-FK on firmware 443 routinely reports `021` (internal process overload timeout) and `022` (transmission timeout) while streaming, with the C++ reference library as well; streaming continues. It does not interpret every VSSP status value. See [architecture](ARCHITECTURE.md) for framing, response routing and decoding.
