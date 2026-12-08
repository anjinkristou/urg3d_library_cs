# API guide

[Documentation home](../README.md) · [API reference](https://anjinkristou.github.io/urg3d_library_cs/api/Urg3d.html) · [Source](https://github.com/anjinkristou/urg3d_library_cs/blob/main/src/Urg3d/Urg3dClient.cs)

## Connection lifecycle

Create one `Urg3dClient` per sensor connection and dispose it with `await using`.

| Member | Behavior |
| --- | --- |
| `Urg3dClient(TimeSpan? operationTimeout = null)` | Defaults to five seconds; requires a positive duration within the supported timer range. |
| `ConnectAsync(host, port = 10940, cancellationToken)` | Opens TCP. Does not initialize measurement tables or start/stop acquisition. Rejects a second connection while connected. The address can also record the session or replay a recording; see [Recording and replay](#recording-and-replay). |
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

Cancelling a queued request does not disconnect an active request. A command the sensor refuses (its reply has a status other than `000`) throws `Urg3dSensorException` and leaves the connection open; after a refused `SetInterlaceAsync`, calibration is reloaded for the settings then in effect, so the client can carry on without initializing again. Cancellation, timeout, sensor error notifications or parsing failures during an active command close the connection so a partial read or late reply cannot affect the next request. A stream timeout (no packet within the operation timeout while reading measurements) also closes it. Later calls then throw `InvalidOperationException` with the original failure as its inner exception. Reconnect explicitly before retrying. There is no automatic retry or reconnect policy.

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

## Recording and replay

A session can be recorded to a file and replayed later through the same `Urg3dClient` methods, so an application can be tested with real sensor data without a sensor, and can switch between live and recorded data in its configuration. The address passed to `ConnectAsync` selects it; the code does not change:

| Address | Effect |
| --- | --- |
| `192.168.0.10` | Live sensor. |
| `192.168.0.10?record=D:\runs` | Live sensor, recording everything sent and received. The value is a file path or an existing folder; in a folder the file is named `sensor-yyyyMMdd-HHmmss-fff.urg3d`. |
| `file:D:\runs\site-a.urg3d` or `file:///D:/runs/site-a.urg3d` | Replays a recording at its recorded pace. The port is ignored. |
| `file:D:\runs\site-a.urg3d?pace=fast&loop=true` | `pace=fast` replays as fast as the application reads; `loop=true` starts the recorded data again when it ends. The defaults are `pace=recorded` and `loop=false`. |

Option values are percent-decoded, so `%20` can stand for a space and `%26` for `&`. An unknown option, an invalid value, or an option that does not apply (such as `pace` on a live address) throws `ArgumentException` before anything is opened. Addresses without `?` or `file:` behave as before. An address read from configuration can therefore create files (`record=`) and read them (`file:`); treat it with the same care as other paths in your configuration.

**Recording.** Each connection writes its own file, created when the connection opens and closed when it ends. Existing files are never overwritten: if the name is taken, for example when the application reconnects, `-2`, `-3` and so on are added before the extension. The file is written at least once per second, so a recording that is still open can be replayed, and a crash loses at most about a second. If writing fails, for example because the disk is full, the session closes with that `IOException` rather than carrying on with an incomplete recording. A failure of the final write when the connection closes is not reported, so that disconnecting never fails. At 1×1 interlace the sensor sends about 20 MB per minute. Recordings include the sensor's identification, serial number included; take this into account before sharing them.

**Replay.** The replayed session runs the same reply handling, error handling, decoding, calibration and frame assembly as a live one:

- Commands are answered at once with the replies recorded for them. A command sent several times gets its recorded replies in order, then the last one again, so `WaitUntilReadyAsync` sees the warm-up as recorded.
- Replay follows the sensor settings the application sends. Interlace, angle tables and measurement data are only ever taken from the part of the recording made with the same settings, so data is never decoded with tables from other settings. Setting a value back to what the sensor reported before anything changed it counts as unchanged, so an application that restores the original interlace replays the data recorded at it.
- A command the recording has no reply for, such as an interlace that was not recorded, or distance-only mode when intensity was recorded, closes the session with `Urg3dProtocolException`: *The recording has no reply to '…' with the current sensor settings.*
- Starting acquisition plays the measurement data recorded for that start. Starting again plays the next recorded acquisition with the same settings, then the last one again.
- At the recorded pace, packets arrive with their recorded timing, and a consumer that is too slow overflows the queue as it would live. At `pace=fast`, packets are delivered as fast as they are read and never overflow the queue.
- When the recorded data ends, `ReadDataAsync`, `ReadLinesAsync` and `ReadFramesAsync` finish as after a stop, with the trailing partial frame returned. With `loop=true` the data starts again instead. Sensor timestamps then jump back, as after a PPS reset, and the frame cut at the loop point is reported as incomplete.
- `RestartAsync` closes the replayed connection; connect again to replay the file from the start. Several clients can replay the same file at once.

Connecting to a recording indexes the file on a background thread; the cancellation token applies but the operation timeout does not, since a long recording on a slow disk can take several seconds. A recording that is still being written replays what had been written when the connection opened.

The file format starts with `URG3DREC` and a format version (currently 1); other files are rejected with `Urg3dProtocolException`. A file cut short replays up to its last complete record.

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
