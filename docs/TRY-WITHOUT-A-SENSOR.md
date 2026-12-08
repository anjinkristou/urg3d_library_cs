# Try it without a sensor

[Documentation home](../README.md) · [Getting started](GETTING-STARTED.md) · [Recording and replay](API.md#recording-and-replay)

The repository includes a short recording of a YVT-35LX-FK, `samples/recordings/demo.urg3d`. The library can replay it in place of a sensor, so you can build, run the samples and write your first application before your sensor is installed. Your code does not change: only the address does.

> [!NOTE]
> Replay is in the source code and will be in the next NuGet release; version 0.1.0 does not include it. Until then, build from a clone of this repository, as below, or [reference the library project](GETTING-STARTED.md#5-add-the-library-to-your-application).

## What the demo contains

| | |
| --- | --- |
| Sensor | YVT-35LX-FK, firmware 443, protocol 2.1; the serial number is replaced by `TEST-ONLY` |
| Data | One complete frame of range and intensity at interlace 1×1 (36 lines) and one at 2×2 (146 lines), the same captures the automated tests use |
| Length | About 0.6 seconds; add `?loop=true` to the address to repeat it |
| Not included | IMU (auxiliary) data, distance-only mode, other interlace settings |

## 1. Build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then in PowerShell:

```powershell
git clone https://github.com/anjinkristou/urg3d_library_cs.git
cd urg3d_library_cs
dotnet build Urg3d.slnx -c Release
```

## 2. Run the samples on the recording

Use `file:` followed by the recording's path where the samples expect a sensor address. Relative paths are relative to the current directory, here the repository root. Keep the quotes: PowerShell would otherwise treat `&` in an address as an operator.

```powershell
dotnet run --project samples/SensorInfo -c Release -- "file:samples/recordings/demo.urg3d"
dotnet run --project samples/StreamPoints -c Release -- "file:samples/recordings/demo.urg3d?loop=true" 5
dotnet run --project samples/InterlaceFrames -c Release -- "file:samples/recordings/demo.urg3d?loop=true" 2 2 3
dotnet run --project samples/RecordCsv -c Release -- "file:samples/recordings/demo.urg3d" demo.csv 5
```

SensorInfo prints:

```text
Vendor:   Hokuyo Automatic Co.,Ltd.
Product:  YVT-35LX-FK
Serial:   TEST-ONLY
Firmware: 443
Protocol: 2.1
```

InterlaceFrames switches the replay to 2×2 and reads three frames of 146 lines each, then restores 1×1:

```text
Original settings: InterlaceSettings { Horizontal = 1, Vertical = 1 }
Frame 146: 146 lines, 10874 echoes; complete=True
Frame 147: 1 lines, 74 echoes; complete=False
Frame 146: 146 lines, 10874 echoes; complete=True
Frame 147: 1 lines, 74 echoes; complete=False
Frame 146: 146 lines, 10874 echoes; complete=True
Restored settings: InterlaceSettings { Horizontal = 1, Vertical = 1 }
```

The incomplete frame after each complete one is where the recording loops back to its start, as described in [replay](API.md#recording-and-replay).

## 3. View it in 3D

```powershell
dotnet run --project samples/PointCloudViewer -c Release
```

Type `file:samples/recordings/demo.urg3d?loop=true` in the address box and click **Connect**. Rotate with the left mouse button, pan with the right and zoom with the wheel. Set **Horizontal** and **Vertical** to 2 and click **Apply interlace** to see the density change. From Visual Studio, give the full path instead, for example `file:C:\src\urg3d_library_cs\samples\recordings\demo.urg3d?loop=true`.

> [!TIP]
> The IMU panel stays empty because the demo has no auxiliary data. Settings the recording does not contain, such as 4×2, end the replay with *The recording has no reply to 'SET:_itl=0,04' with the current sensor settings*; reconnect to continue.

## 4. Use it in your application

Connect with the same address. Everything else is the code you will run against the sensor:

```csharp
using Urg3d;

string address = args.Length > 0 ? args[0] : "file:samples/recordings/demo.urg3d?loop=true";
await using var sensor = new Urg3dClient();
await sensor.ConnectAsync(address); // later: "192.168.0.10"
await sensor.WaitUntilReadyAsync();
await sensor.InitializeAsync();
await sensor.StartAsync();
await foreach (var line in sensor.ReadLinesAsync())
{
    foreach (var point in line.Points)
        Console.WriteLine($"{point.X:F3} {point.Y:F3} {point.Z:F3} m, intensity {point.Intensity}");
    break;
}
```

Keep the address in your application's configuration, so that the same build runs on the recording at your desk and on the sensor in the field.

## Record your own

When the sensor is connected, add `?record=` and a folder or file name to its address. Every sample and every application using the library can record this way:

```powershell
dotnet run --project samples/StreamPoints -c Release -- "192.168.0.10?record=." 10
```

This writes `sensor-<date>-<time>.urg3d` to the current directory. Replay it with `file:` like the demo, at the recorded pace or with `pace=fast` to process it as fast as your code can read. Record each interlace setting you want to replay. See [recording and replay](API.md#recording-and-replay) for the details.

> [!WARNING]
> Your own recordings include the sensor's serial number and everything the sensor saw. Check them before you share them.
