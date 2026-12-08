# URG3D for .NET

[![Build and test](https://github.com/anjinkristou/urg3d_library_cs/actions/workflows/ci.yml/badge.svg)](https://github.com/anjinkristou/urg3d_library_cs/actions/workflows/ci.yml)

A managed C# library targeting **Hokuyo YVT-35LX-F0 and YVT-35LX-FK** sensors over Ethernet using VSSP 2.1.

**.NET 10 LTS · Windows x64 · BSD-2-Clause · Development preview**

[Get started](docs/GETTING-STARTED.md) · [API guide](docs/API.md) · [Examples](samples/README.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Compatibility](docs/COMPATIBILITY.md)

![PointCloudViewer sample showing a live 3D point cloud from a YVT-35LX-FK, colored by range, with IMU charts](docs/images/point-cloud-viewer.png)

*The [PointCloudViewer sample](samples/README.md) at 20×10 interlace: about 535,000 points colored by range, with the IMU panel and the readout for the point under the cursor.*

## Project status

This preview provides sensor identification, VSSP 2.1 initialization, range/intensity streaming with XYZ conversion, frame assembly, interlace control and auxiliary data. It has been tested on a YVT-35LX-FK running firmware 443 and protocol 2.1; YVT-35LX-F0 has not yet been tested. See [compatibility](docs/COMPATIBILITY.md) for what was tested.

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

The library has no native DLL dependency and no runtime NuGet dependencies. It can be referenced from a .NET 10 console, WPF or WinForms application.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then clone or extract this repository and open PowerShell in its root directory.

```powershell
dotnet build Urg3d.slnx -c Release
dotnet run --project samples/SensorInfo -- --help
```

Connect your PC to the sensor network. Use the sensor's configured address; `192.168.0.10` below is an example, not a discovery result.

```powershell
dotnet run --project samples/SensorInfo -- 192.168.0.10 10940
```

The sample prints the vendor, product, serial number, firmware and protocol. It sends only the information query: it does not start scanning or change sensor settings. See [network setup and expected output](docs/GETTING-STARTED.md).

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

Use your sensor's address before running. For exception handling, timeouts and UI integration, see the [API guide](docs/API.md). You can also build a [local NuGet package](docs/GETTING-STARTED.md#use-a-local-nuget-package) from the source.

## Documentation

| I want to… | Guide |
| --- | --- |
| Connect my first sensor | [Getting started](docs/GETTING-STARTED.md) |
| Understand the public API | [API guide](docs/API.md) |
| Find tested configurations | [Compatibility](docs/COMPATIBILITY.md) |
| Diagnose a connection or protocol issue | [Troubleshooting](docs/TROUBLESHOOTING.md) |
| Report an issue or request a feature | [Support](SUPPORT.md) |
| Build, test or contribute | [Contributing](CONTRIBUTING.md) |
| Understand protocol implementation | [Architecture](docs/ARCHITECTURE.md) |
| See changes | [Changelog](CHANGELOG.md) |

## License and upstream

Distributed under the [BSD 2-Clause license](LICENSE). Protocol behavior is based on the [URG3D C++ library](https://github.com/UrgNetwork/urg3d_library); see [upstream attribution](THIRD-PARTY-NOTICES.md) for the reference revision. This C# implementation has its own API and validation history.
