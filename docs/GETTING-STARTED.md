# Getting started

[Documentation home](../README.md) · [Troubleshooting](TROUBLESHOOTING.md)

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

## 2. Check the sensor network

Find the sensor's configured address and port in your installation records or sensor configuration. Configure the PC's Ethernet interface for the appropriate network according to the sensor manual. The library does not discover sensors or configure IP addresses.

Replace this example address with your sensor address:

```powershell
Test-NetConnection -ComputerName 192.168.0.10 -Port 10940
```

`TcpTestSucceeded: True` confirms TCP reachability, not protocol compatibility. The library defaults to port `10940`; use the configured port if different. Close other sensor client applications while evaluating the sample.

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

## 4. Add the library to your application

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
dotnet add artifacts/PackageExample/PackageExample.csproj package Urg3d --version 0.1.0-alpha.1 --source $packageSource
```

The package contains the managed library, IntelliSense XML documentation, license and upstream notices. Use an exact preview version when reproducing results. Public API compatibility may change during the preview period.

## Next steps

Review [API lifecycle and errors](API.md) and [compatibility](COMPATIBILITY.md). To stream points, see the [examples](../samples/README.md), for example `dotnet run --project samples/RecordCsv -c Release -- 192.168.0.10 scan.csv 5`.
