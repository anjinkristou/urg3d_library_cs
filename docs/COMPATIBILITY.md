# Compatibility

[Documentation home](../README.md)

## Software

| Configuration | Status |
| --- | --- |
| .NET 10 (`net10.0`) | Target framework |
| Windows x64 | Release build and automated tests pass |
| Linux / macOS / ARM64 | Not tested |
| .NET Framework / .NET 8 / .NET 9 | Not targeted |
| Native runtime libraries | None required |

The automated tests use memory streams and localhost TCP, including a replay of packets recorded from a YVT-35LX-FK. They do not connect to a physical sensor.

## Devices and protocol

| Device | Firmware | Protocol | Status |
| --- | --- | --- | --- |
| YVT-35LX-FK (Quiet Type) | 443 | 2.1 | Tested; see below |
| YVT-35LX-F0 | — | VSSP 2.1 (manufacturer specification) | Targeted; not yet tested |
| Other models | — | — | Not supported |

Hokuyo lists both variants with Ethernet TCP/IP and VSSP 2.1 on the [official product page](https://www.hokuyo-aut.jp/search/single.php?serial=224). Initialization accepts only YVT-35LX sensors reporting protocol 2.1 or 2.2 and uses only interlace and angle-table queries. VSSP 2.3 features are not supported.

## Tested on YVT-35LX-FK, firmware 443

- **Decoding:** range/intensity packets recorded at interlace 1×1 and 2×2 decode to the same spot, echo, intensity, range, angle and XYZ values as the C++ reference library (largest difference about 1 × 10⁻¹⁴). A trimmed copy of the recordings is replayed by the automated tests.
- **Live use:** every sample and public client method was exercised against the sensor: identification, readiness wait, distance and distance/intensity streaming (about 700 lines/s at 1×1), CSV recording with up to three echoes per spot, interlace changes and frame assembly at 2×2 and 4×3, auxiliary streaming at 1,000 samples/s, stop/restart, cancellation, reconnection, raw commands and sensor restart.
- **Interlace:** point counts and frame times measured from 1×1 to 20×10; see [point density and interlace](INTERLACE.md#measured-on-a-yvt-35lx-fk).
- **Sensor notifications:** while streaming, the sensor occasionally reports `_er` `021` (internal process overload timeout) and `022` (transmission timeout). The C++ reference library receives the same notifications; streaming continues.

Recordings (`.urg3d`, format version 1) hold the packets exactly as the sensor sent them, so a recording is specific to the firmware it was made with, and replaying it checks an application against that firmware's data.

Not yet tested: YVT-35LX-F0, other firmware revisions, comparison of auxiliary values with the reference library (values are physically plausible: about 1 g at rest), PPS timing, and long-running streams.

## Release policy

Until 1.0, the API may change between minor versions. Before upgrading, review the [changelog](../CHANGELOG.md), pin the package version and recheck your application with your sensor.
