# Getting started

[Documentation home](../README.md) · [Troubleshooting](TROUBLESHOOTING.md)

This guide takes you from a new sensor to your first application: wire the sensor, set up the PC's network, read the sensor's identification, then stream points.

> [!TIP]
> No sensor yet? Start with [Try it without a sensor](TRY-WITHOUT-A-SENSOR.md): the samples and your own code run on a recording included in the repository.

```mermaid
flowchart LR
    psu["DC power supply<br/>12 V or 24 V"] --> sensor["YVT-35LX<br/>192.168.0.10, TCP 10940"]
    sensor <-- "Ethernet 100BASE-TX" --> pc["Windows PC<br/>for example 192.168.0.100"]
    pc --> app["Your .NET 10 application<br/>using Urg3d"]
```

## Prerequisites

- A Windows x64 PC with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The runtime alone cannot build the samples.
- A powered YVT-35LX-F0 or YVT-35LX-FK and Ethernet access to its configured IP address and TCP port. Both are implementation targets; see the [validation status](COMPATIBILITY.md).
- A local copy of this repository, obtained with Git or the repository's ZIP download.

Open PowerShell in the repository root. Check the SDK:

```powershell
dotnet --list-sdks
dotnet --version
```

A stable `10.0.xxx` SDK should be selected. `global.json` permits newer .NET 10 feature bands. Visual Studio is optional for command-line use.

## 1. Build

```powershell
dotnet build Urg3d.slnx -c Release
```

The first build restores test dependencies from NuGet and needs Internet access. The library itself has no runtime package dependencies.

## 2. Connect the sensor and check the network

1. **Power.** Supply 12 V or 24 V DC (10–30 V). At 12 V the sensor draws about 1.5 A while starting and 0.8 A in operation. Power and Ethernet cables are sold separately by Hokuyo.
2. **Ethernet.** Connect the sensor to the PC directly or through a switch. The interface is 100BASE-TX.
3. **Addresses.** A new sensor uses `192.168.0.10`, TCP port `10940`. Give the PC's Ethernet adapter a fixed address on the same network: in Windows **Settings > Network & internet > Ethernet > IP assignment > Edit**, choose **Manual**, turn on IPv4 and enter, for example, IP address `192.168.0.100`, subnet mask `255.255.255.0`, no gateway. If your sensor was given another address, use that network instead; your installation records or the sensor configuration tool show it. The library does not discover sensors or change their address.
4. **Warm-up.** After power-on the sensor needs about 60 seconds before it sends measurements, and 2 to 3 minutes for a stable vertical scan. `WaitUntilReadyAsync` waits for the first part; the samples call it for you.

> [!NOTE]
> Only one application should talk to the sensor at a time. Close other sensor tools, such as a running viewer, before starting a sample.

Check that the PC reaches the sensor. Replace the example address with your sensor's address if it differs:

```powershell
Test-NetConnection -ComputerName 192.168.0.10 -Port 10940
```

`TcpTestSucceeded: True` confirms TCP reachability, not protocol compatibility. The library defaults to port `10940`; use the configured port if different. If the test fails, see [troubleshooting](TROUBLESHOOTING.md).

## 3. Read sensor information

```powershell
dotnet run --project samples/SensorInfo -c Release -- 192.168.0.10 10940
```

The output contains these five fields, populated from your device:

```text
Vendor:   <vendor reported by sensor>
Product:  <model reported by sensor>
Serial:   <serial reported by sensor>
Firmware: <firmware reported by sensor>
Protocol: <protocol reported by sensor>
```

This is an output-format illustration, not a hardware capture. Press Ctrl+C to cancel. A successful query exits with code 0; [sample usage](../samples/SensorInfo/README.md) describes other exit codes.

The command sends `VER` only. Opening the connection does not stop an existing stream, unlike the upstream C++ `open()` method. Unrelated packets are discarded while waiting for the response.

## 4. Stream points and see them in 3D

```powershell
dotnet run --project samples/StreamPoints -c Release -- 192.168.0.10 5
dotnet run --project samples/PointCloudViewer -c Release
```

StreamPoints waits for warm-up, streams for 5 seconds and prints a summary, for example `Stopped. 3524 lines, 262882 points, 5010 auxiliary samples.` In the viewer, type the sensor's address, click **Connect**, and try **Horizontal** 10 and **Vertical** 5 with **Apply interlace** to see the point cloud fill in. The [interlace guide](INTERLACE.md) explains the settings and what each costs.

## 5. Add the library to your application

For development, use a project reference. Run from the parent directory containing `urg3d_library_cs`:

```powershell
dotnet new console -n SensorApp -f net10.0
dotnet add SensorApp/SensorApp.csproj reference urg3d_library_cs/src/Urg3d/Urg3d.csproj
```

Use the complete example in the [README](../README.md#use-in-your-application), then run `dotnet run --project SensorApp` from that parent directory.

## Use a local NuGet package

Released versions are on [nuget.org](https://www.nuget.org/packages/Urg3d). To test a package built from the source, run from the repository root:

```powershell
dotnet pack src/Urg3d -c Release -o artifacts/packages
$packageSource = (Resolve-Path artifacts/packages).Path
dotnet new console -n PackageExample -o artifacts/PackageExample -f net10.0
dotnet add artifacts/PackageExample/PackageExample.csproj package Urg3d --version 0.1.0 --source $packageSource
```

The package contains the managed library, IntelliSense XML documentation, license and upstream notices. Use an exact preview version when reproducing results. Public API compatibility may change during the preview period.

## Next steps

- [API guide](API.md): connection lifetime, errors, streaming, frames and recording.
- [Examples](../samples/README.md): every sample, for example `dotnet run --project samples/RecordCsv -c Release -- 192.168.0.10 scan.csv 5` to save points to CSV.
- [Point density and interlace](INTERLACE.md): choose between detail and refresh rate.
- [Compatibility](COMPATIBILITY.md): what has been tested.
