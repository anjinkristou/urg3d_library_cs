# Samples

[Documentation home](../README.md)

| Sample | Purpose | Hardware required |
| --- | --- | --- |
| [SensorInfo](SensorInfo/README.md) | Query vendor, product, serial, firmware and protocol | Yes, except `--help` |
| [StreamPoints](StreamPoints/Program.cs) | Stream range/intensity lines and auxiliary data, printing a summary | Yes, except `--help` |
| [RecordCsv](RecordCsv/Program.cs) | Record every echo (XYZ, polar, intensity, timestamps) to a new CSV file | Yes, except `--help` |
| [Auxiliary](Auxiliary/Program.cs) | Stream gyro, acceleration and temperature | Yes, except `--help` |
| [PointCloudViewer](PointCloudViewer/MainWindow.xaml.cs) | WPF window: live 3D point cloud (drag to rotate, wheel to zoom), sensor information and interlace selection; restores the original interlace on disconnect | Yes; changes sensor settings while connected |
| [InterlaceFrames](InterlaceFrames/Program.cs) | Temporarily change interlace and read assembled frames; restores the original settings | Yes, except `--help`; changes sensor settings |

Run samples from the repository root using the .NET 10 SDK, or from Visual Studio (see below). Most samples are console applications; PointCloudViewer is a Windows (WPF) application, so the solution builds on Windows only. Run any sample with `--help` for its arguments. Measurement samples wait for sensor warm-up, initialize calibration, and stop acquisition on exit or Ctrl+C. Exit codes: 0 success, 1 failure or no data, 2 invalid arguments, 130 cancelled.

## Visual Studio

Open `Urg3d.slnx` in Visual Studio 2026, which supports .NET 10 and the `.slnx` solution format. In Solution Explorer, right-click a sample, choose **Set as Startup Project**, then press F5.

Each sample has launch profiles in `Properties/launchSettings.json`. The default profile connects to `192.168.0.10`, the sensor's factory-default address; the `(help)` profile prints the sample's arguments. To use another address or options, edit **Command line arguments** under **Debug > *sample* Debug Properties**, or edit the file.

| Sample | Default profile arguments |
| --- | --- |
| SensorInfo | `192.168.0.10` |
| StreamPoints | `192.168.0.10 5` (stream for 5 seconds) |
| RecordCsv | `192.168.0.10 . 5` (writes `scan-<date>-<time>.csv` to the working directory: the output folder in Visual Studio, the project folder with `dotnet run`) |
| Auxiliary | `192.168.0.10 5` |
| InterlaceFrames | `192.168.0.10 2 2 3` (temporarily sets 2×2 interlace, reads 3 frames, restores the original settings) |

A sample started without valid arguments prints its usage and exits with code 2.

PointCloudViewer takes no arguments: enter the sensor address in the window and click **Connect**. It reads on a background task and redraws about 15 times per second, keeping the latest points for each line so high interlace settings fill in progressively. Points are colored by range, from blue (near) to red (10 m and beyond).

