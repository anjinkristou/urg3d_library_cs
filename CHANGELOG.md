# Changelog

Preview APIs may change between versions.

## 0.1.0-alpha.1 (2026-12-07)

Initial preview for YVT-35LX-F0 and YVT-35LX-FK sensors using VSSP 2.1.

- Managed .NET 10 TCP client with a single receive loop, command/response routing, cancellation and timeouts.
- Sensor identification (`VER`), readiness wait, and initialization with interlace and angle tables.
- Distance and distance/intensity streaming with multiple echoes, polar angles and XYZ coordinates, delivered through a bounded queue that fails on overflow instead of dropping data.
- Frame assembly with explicit completeness, interlace get/set, auxiliary gyro/acceleration/temperature data, raw commands and restart.
- SensorInfo, StreamPoints, RecordCsv, Auxiliary and InterlaceFrames console samples with Visual Studio launch profiles, and a PointCloudViewer WPF sample: live 3D point cloud colored by range, height or intensity, orbit/pan/zoom navigation, an adaptive ±35 m grid, point readout under the cursor, live IMU charts, sensor information and interlace control.
- Automated tests, including a replay of YVT-35LX-FK recordings checked against the C++ reference library.
- API, architecture, compatibility and troubleshooting documentation; packaged XML API documentation.
