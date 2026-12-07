# Recorded fixtures

Synthetic packets live in the unit tests. Recordings added here should state firmware, protocol, settings and expected outputs.

## YVT-35LX-FK firmware 443, protocol 2.1

Recorded from a physical sensor. No VER response or serial number is included.

| File | Contents |
| --- | --- |
| `yvt35lx-fk-443-calibration-1-1.json`, `-2-2.json` | Raw `GET:_itl`, `GET:_itv`, `GET:tblh` and `GET:tvNN` response packets (hex) at interlace 1×1 and 2×2 |
| `yvt35lx-fk-443-range-1-1.bin` | 37 consecutive `_ri` packets: one full frame (36 lines) and the first line of the next |
| `yvt35lx-fk-443-range-2-2.bin` | 147 consecutive `_ri` packets: one full frame (146 lines over 2×2 fields) and the first line of the next |
| `yvt35lx-fk-443-native-*.csv` | Output of the C++ reference library for the first two packets of each range file: `line,spot,echo,x,y,z,range_m,horizontal_rad,vertical_rad,intensity` |

`HardwareReplayTests` serves these packets from a localhost fake sensor and compares the managed output with the reference rows.
