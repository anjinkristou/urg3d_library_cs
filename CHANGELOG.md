# Changelog

Until 1.0, the API may change between minor versions.

## Unreleased

- ExportPointCloud sample: captures one complete frame at a chosen interlace and writes binary PLY and PCD with intensity, echo, range and a color by range.
- [Sample point clouds](docs/SAMPLE-DATA.md) from a YVT-35LX-FK at five interlace settings, from 1×1 to 20×10, as PLY and PCD.

## 0.2.0 (2026-12-08)

- Recording and replay of sensor sessions, selected by the address passed to `ConnectAsync`: `192.168.0.10?record=D:\runs` records a live session, and `file:D:\runs\site-a.urg3d`, optionally with `?pace=fast` and `&loop=true`, replays it through the same client methods. See the [API guide](docs/API.md#recording-and-replay).
- A command the sensor refuses (a reply with a status other than `000`) no longer closes the connection. After a refused `SetInterlaceAsync`, calibration is reloaded for the settings then in effect, so the application can restore its settings or try other values without reconnecting.
- Fixed: the stream timeout also counted the time the application spent on each item, so a consumer that kept the queue busy for longer than the operation timeout got a false `TimeoutException` ("No measurement packet arrived"). It now runs only while waiting for a packet.
- A demo recording, `samples/recordings/demo.urg3d`, to run the samples and try the library without a sensor ([guide](docs/TRY-WITHOUT-A-SENSOR.md)).
- The InterlaceFrames sample reads range and intensity instead of range only.
- Documentation: [point density and interlace](docs/INTERLACE.md) with measurements and screenshots from 1×1 to 20×10, sensor wiring and network setup in [getting started](docs/GETTING-STARTED.md), issue forms, and a [documentation site](https://anjinkristou.github.io/urg3d_library_cs/) with an API reference.

## 0.1.0 (2026-12-07)

First release. Changes since 0.1.0-alpha.1:

- A stream timeout closes the connection, like a command timeout, so stopping no longer waits on the silent link and the original `TimeoutException` is no longer replaced by a second one.
- After the connection has closed, calls throw "The sensor session has closed; reconnect before retrying." with the original failure as the inner exception, instead of "Connect to the sensor first."
- `SendCommandAsync("RST")` accepts the sensor's empty reply, as `RestartAsync` does.
- `DisconnectAsync`, like disposal, still closes the connection when stopping acquisition fails with an I/O error or timeout.
- Routine `0xx` sensor notifications (such as `021`/`022` timeouts) that arrive when not acquiring, for example right after connecting or while stopping, are now dropped instead of closing the session. A busy sensor could otherwise fail a connection or an interlace change with "Connect to the sensor first."
- PointCloudViewer: perspective view, on by default, with an orthographic option; panning moves the point grabbed with the cursor, zooming moves toward the point under the cursor, and grid lines and labels thin out with distance.
- PointCloudViewer: faster redraws (about 40% faster while rotating a 20×10 cloud), from a cached grid, color lookup tables and subsampling before per-point work; idle redraws are paced from the start of each redraw, so they reach about 30 per second when drawing is quick.
- PointCloudViewer: a stream failure is reported as such, instead of as a null reference error or "Connect to the sensor first."; if the interlace setting could not be restored, the message says so.

## 0.1.0-alpha.1 (2026-12-07)

Initial preview for YVT-35LX-F0 and YVT-35LX-FK sensors using VSSP 2.1.

- Managed .NET 10 TCP client with a single receive loop, command/response routing, cancellation and timeouts.
- Sensor identification (`VER`), readiness wait, and initialization with interlace and angle tables.
- Distance and distance/intensity streaming with multiple echoes, polar angles and XYZ coordinates, delivered through a bounded queue that fails on overflow instead of dropping data.
- Frame assembly with explicit completeness, interlace get/set, auxiliary gyro/acceleration/temperature data, raw commands and restart.
- SensorInfo, StreamPoints, RecordCsv, Auxiliary and InterlaceFrames console samples with Visual Studio launch profiles, and a PointCloudViewer WPF sample: live 3D point cloud colored by range, height or intensity, orbit/pan/zoom navigation, an adaptive ±35 m grid, point readout under the cursor, live IMU charts, sensor information and interlace control.
- Automated tests, including a replay of YVT-35LX-FK recordings checked against the C++ reference library.
- API, architecture, compatibility and troubleshooting documentation; packaged XML API documentation.
