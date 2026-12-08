# URG3D for .NET

[![Build and test](https://github.com/anjinkristou/urg3d_library_cs/actions/workflows/ci.yml/badge.svg)](https://github.com/anjinkristou/urg3d_library_cs/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Urg3d?label=NuGet)](https://www.nuget.org/packages/Urg3d)
[![Documentation](https://img.shields.io/badge/docs-site-blue)](https://anjinkristou.github.io/urg3d_library_cs/)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License: BSD-2-Clause](https://img.shields.io/badge/license-BSD--2--Clause-green)](https://github.com/anjinkristou/urg3d_library_cs/blob/main/LICENSE)

A managed C# library for the **Hokuyo YVT-35LX-F0 and YVT-35LX-FK** 3D scanning range finders, over Ethernet using VSSP 2.1. Stream 3D point clouds with range, intensity and multiple echoes, control interlace, read the built-in IMU, and record sessions to replay later without the sensor.

**.NET 10 LTS · Windows x64 · BSD-2-Clause · Development preview**

[Get started](docs/GETTING-STARTED.md) · [Try without a sensor](docs/TRY-WITHOUT-A-SENSOR.md) · [Interlace](docs/INTERLACE.md) · [Sample point clouds](docs/SAMPLE-DATA.md) · [API guide](docs/API.md) · [Examples](samples/README.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Documentation site](https://anjinkristou.github.io/urg3d_library_cs/)

![The same room scanned by a YVT-35LX-FK at six interlace settings, from 2,700 to 536,000 points per frame](docs/images/interlace.gif)

*One room, one sensor position, six [interlace settings](docs/INTERLACE.md): from 2,682 points at 1×1, 20 times per second, to 536,348 points at 20×10, every 10 seconds. Shown in the [PointCloudViewer sample](samples/README.md).*

## Highlights

- **Dense 3D point clouds.** Every echo as XYZ in meters, with range, angles, intensity and sensor timestamps, line by line or as complete frames.
- **Interlace up to 20 × 10.** Trade refresh rate for detail, up to 200 times the points of a single scan:

  | Interlace | Points per frame | New frame every |
  | --- | ---: | ---: |
  | 1 × 1 | about 2,700 | 0.05 s |
  | 5 × 5 | about 67,000 | 1.3 s |
  | 20 × 10 | about 536,000 | 10 s |

- **PLY and PCD export.** Save frames for CloudCompare, Open3D or PCL; [sample point clouds](docs/SAMPLE-DATA.md) from 2,700 to 532,000 points are ready to download.
- **Record and replay.** Add `?record=` to the sensor address to record a session; replay it with a `file:` address. Your application's code does not change.
- **IMU.** Gyro, acceleration and temperature at 1,000 samples per second.
- **Plain .NET.** Async API with cancellation and timeouts, sensor errors as exceptions, no native DLLs and no runtime package dependencies.

## How it fits together

```mermaid
flowchart LR
    sensor["YVT-35LX<br/>192.168.0.10:10940"] -- "VSSP 2.1 over TCP" --> client
    file[("Recording<br/>.urg3d")] -- "file:… address" --> client
    client -- "?record= address" --> file
    subgraph lib ["Urg3d library"]
        client["Urg3dClient"] --> decode["Decoding and<br/>calibration"] --> frames["Lines, frames<br/>and IMU samples"]
    end
    frames --> app["Your application"]
```

The application talks only to `Urg3dClient`. Whether the data comes from a sensor or from a recording depends only on the address it connects to, so code tested on a recording runs unchanged on the sensor.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then clone the repository and build it in PowerShell:

```powershell
git clone https://github.com/anjinkristou/urg3d_library_cs.git
cd urg3d_library_cs
dotnet build Urg3d.slnx -c Release
```

**No sensor yet?** Stream the included demo recording:

```powershell
dotnet run --project samples/StreamPoints -c Release -- "file:samples/recordings/demo.urg3d?loop=true" 5
```

**With a sensor** on the PC's network (a new sensor uses `192.168.0.10`; [network setup](docs/GETTING-STARTED.md#2-connect-the-sensor-and-check-the-network)):

```powershell
dotnet run --project samples/SensorInfo -c Release -- 192.168.0.10
dotnet run --project samples/PointCloudViewer -c Release
```

SensorInfo prints the vendor, product, serial number, firmware and protocol; it only queries the sensor and changes nothing. In the viewer, type the address and click **Connect**.

> [!NOTE]
> Allow about a minute after powering the sensor before it sends measurements. The samples wait for it.

## Use in your application

Create a console application and add the [Urg3d package](https://www.nuget.org/packages/Urg3d) from NuGet:

```powershell
dotnet new console -n SensorApp -f net10.0
dotnet add SensorApp/SensorApp.csproj package Urg3d
```

To build against the source instead, run the same from the parent directory containing `urg3d_library_cs`, with `reference urg3d_library_cs/src/Urg3d/Urg3d.csproj` in place of `package Urg3d`.

Replace `SensorApp/Program.cs` with:

```csharp
using Urg3d;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
await using var sensor = new Urg3dClient();
await sensor.ConnectAsync("192.168.0.10", cancellationToken: cancellation.Token);
var info = await sensor.GetSensorInfoAsync(cancellation.Token);
Console.WriteLine($"{info.Product} | Firmware {info.FirmwareVersion} | {info.ProtocolVersion}");
```

Use your sensor's address before running. To stream points:

```csharp
await sensor.WaitUntilReadyAsync();
await sensor.InitializeAsync();
await sensor.StartAsync();
await foreach (var frame in sensor.ReadFramesAsync())
{
    if (!frame.IsComplete) continue;
    Console.WriteLine($"Frame {frame.FrameNumber}: {frame.Lines.Sum(line => line.Points.Count)} points");
}
```

For exception handling, timeouts and UI integration, see the [API guide](docs/API.md).

## Project status

This preview provides sensor identification, VSSP 2.1 initialization, range/intensity streaming with XYZ conversion, frame assembly, interlace control, auxiliary data, and recording and replay. It has been tested on a YVT-35LX-FK running firmware 443 and protocol 2.1; YVT-35LX-F0 has not yet been tested. See [compatibility](docs/COMPATIBILITY.md) for what was tested.

<details>
<summary>Capabilities</summary>

| Capability | Availability |
| --- | --- |
| Connect and disconnect over TCP | Implemented |
| Read vendor, model, serial, firmware and protocol | Implemented (`VER`) |
| Cancellation, timeouts and sensor errors | Implemented |
| Range, intensity, multiple echoes and XYZ | Implemented |
| Frame assembly and interlace settings | Implemented |
| Auxiliary gyro, acceleration and temperature | Implemented; values not yet compared with the reference library |
| Recording and replay of sensor sessions | Implemented: select it with the address, for example `192.168.0.10?record=D:\runs` or `file:D:\runs\site-a.urg3d` ([API guide](docs/API.md#recording-and-replay)) |
| CSV recording | Sample (`samples/RecordCsv`) |
| Live 3D point-cloud view | Sample (`samples/PointCloudViewer`, WPF) |

</details>

The library can be referenced from a .NET 10 console, WPF or WinForms application.

![PointCloudViewer sample showing a live 3D point cloud from a YVT-35LX-FK, colored by range, with IMU charts](docs/images/point-cloud-viewer.png)

*The [PointCloudViewer sample](samples/README.md) at 20×10 interlace: about 535,000 points colored by range, with the IMU panel and the readout for the point under the cursor.*

## Documentation

The guides are also published as a [documentation site](https://anjinkristou.github.io/urg3d_library_cs/) with a full API reference.

| I want to… | Guide |
| --- | --- |
| Connect my first sensor | [Getting started](docs/GETTING-STARTED.md) |
| Try the library before my sensor is installed | [Try it without a sensor](docs/TRY-WITHOUT-A-SENSOR.md) |
| Choose between point density and refresh rate | [Point density and interlace](docs/INTERLACE.md) |
| Inspect real data in CloudCompare, Open3D or PCL | [Sample point clouds](docs/SAMPLE-DATA.md) |
| Understand the public API | [API guide](docs/API.md) |
| Look up a type or member | [API reference](https://anjinkristou.github.io/urg3d_library_cs/api/Urg3d.html) |
| Find tested configurations | [Compatibility](docs/COMPATIBILITY.md) |
| Diagnose a connection or protocol issue | [Troubleshooting](docs/TROUBLESHOOTING.md) |
| Report an issue or request a feature | [Support](SUPPORT.md) |
| Build, test or contribute | [Contributing](CONTRIBUTING.md) |
| Understand protocol implementation | [Architecture](docs/ARCHITECTURE.md) |
| See changes | [Changelog](CHANGELOG.md) |

## License and upstream

Distributed under the [BSD 2-Clause license](https://github.com/anjinkristou/urg3d_library_cs/blob/main/LICENSE). Protocol behavior is based on the [URG3D C++ library](https://github.com/UrgNetwork/urg3d_library); see [upstream attribution](THIRD-PARTY-NOTICES.md) for the reference revision. This C# implementation has its own API and validation history.
