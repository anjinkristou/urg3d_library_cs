# Samples

[Documentation home](../README.md)

| Sample | Purpose | Hardware required |
| --- | --- | --- |
| [SensorInfo](SensorInfo/README.md) | Query vendor, product, serial, firmware and protocol | Yes, except `--help` |
| [StreamPoints](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/StreamPoints/Program.cs) | Stream range/intensity lines and auxiliary data, printing a summary | Yes, except `--help` |
| [RecordCsv](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/RecordCsv/Program.cs) | Record every echo (XYZ, polar, intensity, timestamps) to a new CSV file | Yes, except `--help` |
| [Auxiliary](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/Auxiliary/Program.cs) | Stream gyro, acceleration and temperature | Yes, except `--help` |
| [PointCloudViewer](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/PointCloudViewer/MainWindow.xaml.cs) | WPF window: live 3D point cloud in perspective or orthographic view, colored by range, height or intensity, live IMU charts, axes, adaptive grid and point coordinates under the cursor, sensor information and interlace selection; restores the original interlace on disconnect | Yes; changes sensor settings while connected |
| [ExportPointCloud](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/ExportPointCloud/Program.cs) | Capture one complete frame at a chosen interlace and save it as PLY or PCD for CloudCompare, MeshLab, Open3D or PCL ([sample files](../docs/SAMPLE-DATA.md)) | Yes, except `--help`; changes sensor settings while capturing |
| [InterlaceFrames](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/InterlaceFrames/Program.cs) | Temporarily change interlace and read assembled frames of range and intensity; restores the original settings ([what interlace does](../docs/INTERLACE.md)) | Yes, except `--help`; changes sensor settings |

Run samples from the repository root using the .NET 10 SDK, or from Visual Studio (see below). Most samples are console applications; PointCloudViewer is a Windows (WPF) application, so the solution builds on Windows only. Run any sample with `--help` for its arguments. Measurement samples wait for sensor warm-up, initialize calibration, and stop acquisition on exit or Ctrl+C. Exit codes: 0 success, 1 failure or no data, 2 invalid arguments, 130 cancelled.

## Visual Studio

Open `Urg3d.slnx` in Visual Studio 2026, which supports .NET 10 and the `.slnx` solution format. In Solution Explorer, right-click a sample, choose **Set as Startup Project**, then press F5.

Each sample has launch profiles in `Properties/launchSettings.json`. The default profile connects to `192.168.0.10`, the sensor's factory-default address; the `(help)` profile prints the sample's arguments. To use another address or options, edit **Command line arguments** under **Debug > *sample* Debug Properties**, or edit the file.

| Sample | Default profile arguments |
| --- | --- |
| SensorInfo | `192.168.0.10` |
| StreamPoints | `192.168.0.10 5` (stream for 5 seconds) |
| RecordCsv | `192.168.0.10 . 5` (writes `scan-<date>-<time>.csv` to the working directory: the output folder in Visual Studio, the current directory with `dotnet run`) |
| Auxiliary | `192.168.0.10 5` |
| ExportPointCloud | `192.168.0.10 2 2 scan-2x2.ply scan-2x2.pcd` (captures one 2×2 frame, restores the original settings) |
| InterlaceFrames | `192.168.0.10 2 2 3` (temporarily sets 2×2 interlace, reads 3 frames, restores the original settings) |

A sample started without valid arguments prints its usage and exits with code 2.

Every sample accepts the [recording and replay addresses](../docs/API.md#recording-and-replay) in place of the sensor address. No sensor yet? Run them on the included demo recording, for example `dotnet run --project samples/StreamPoints -- "file:samples/recordings/demo.urg3d?loop=true" 5`; see [Try it without a sensor](../docs/TRY-WITHOUT-A-SENSOR.md). For example, `dotnet run --project samples/StreamPoints -- "192.168.0.10?record=." 10` streams for 10 seconds and records the session to the working directory; then type `file:` followed by that file's path, with `?loop=true` if you like, in the PointCloudViewer address box to view it without the sensor. A replayed sample does not change any sensor, so the viewer's interlace selection works only with settings the recording contains.

PointCloudViewer takes no arguments: enter the sensor address in the window and click **Connect**. It reads on a background task and keeps the latest points for each line, so high interlace settings fill in progressively. It redraws up to 30 times per second, and on every display frame while you rotate, pan or zoom. With very dense clouds (more than about 150,000 points, for example 20×10 interlace) it draws an evenly spread subset while you navigate and the full cloud when you stop. The status bar shows the point count, received lines per second and redraws per second. **Perspective** (on by default) draws nearer things larger, as the eye sees them; turn it off for an orthographic view, where every distance has the same scale, which is easier for comparing sizes. **Color by** selects the coloring, and the color bar below the view shows the current scale:

- **Range:** blue (0 m) to red (10 m and beyond).
- **Height:** blue to red, from the lowest to the highest point in the cloud.
- **Intensity:** dark gray to white on a log scale between the 2nd and 99.5th percentile of the cloud. Intensity can span more than a decade, from dark materials to reflective targets, so the log scale keeps ordinary surfaces distinguishable while reflective targets stand out in white.

Reading intensity:

- It measures the near-infrared light returned to the sensor, not visible color, so a surface's appearance to the eye is only a rough guide.
- It also depends on distance: on a YVT-35LX-FK, surfaces within about 2 m read noticeably higher than the same surface farther away. Compare materials at a similar range. For example, hover over a target and over the wall next to it.
- Highly reflective material, such as reflective tape or sheeting, reads far above ordinary surfaces and is easy to spot.

| Mouse | Action |
| --- | --- |
| Left-drag | Rotate around the point under the cursor (over empty space, around the spot under the cursor at the depth of the view center); the pivot stays in place and is marked in yellow; dragging across the full view width turns half a revolution |
| Right- or middle-drag | Pan: the point grabbed follows the cursor |
| Wheel | Zoom toward the point under the cursor; in perspective the view moves toward it but never past it |
| Double-click | Reset the view |
| Hover | Show the front-most point under the cursor: X, Y, Z, range, angles and intensity |

The red, green and blue lines are the sensor's X, Y and Z axes (1 m long; X points to horizontal angle 0°, Z up, as in the upstream library). The grid lies on the sensor's XY plane and covers ±35 m around the sensor. Its spacing follows the zoom in 1-2-5 steps from 0.1 m to 10 m, with brighter lines every power of ten (for example 1 m lines with brighter lines every 10 m), and the status bar shows the current spacing. Lines that the view tilt packs tightly fade out instead of filling the view. Distance labels along the X and Y axes are spaced so they never overlap; in perspective, distant labels thin out to round values such as 10 m and 20 m.

**IMU** (on by default) also streams the auxiliary data and shows a panel with the last 5 seconds of acceleration (g) and angular velocity (degrees per second), the tilt from upright and the IMU temperature. The IMU samples at 1 kHz and picks up vibration from the scanning head, so each plotted point averages one auxiliary packet. The panel uses the IMU's own axes, which differ from the point cloud's: on a YVT-35LX-FK standing upright, IMU Y reads about +1 g, so IMU Y points up. Tilt from upright is the angle between the measured acceleration and IMU +Y, so it is only meaningful while the sensor is still. Toggling **IMU** while connected restarts the stream.

