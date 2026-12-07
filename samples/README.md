# Samples

[Documentation home](../README.md)

| Sample | Purpose | Hardware required |
| --- | --- | --- |
| [SensorInfo](SensorInfo/README.md) | Query vendor, product, serial, firmware and protocol | Yes, except `--help` |
| [StreamPoints](StreamPoints/Program.cs) | Stream range/intensity lines and auxiliary data, printing a summary | Yes, except `--help` |
| [RecordCsv](RecordCsv/Program.cs) | Record every echo (XYZ, polar, intensity, timestamps) to a new CSV file | Yes, except `--help` |
| [Auxiliary](Auxiliary/Program.cs) | Stream gyro, acceleration and temperature | Yes, except `--help` |
| [InterlaceFrames](InterlaceFrames/Program.cs) | Temporarily change interlace and read assembled frames; restores the original settings | Yes, except `--help`; changes sensor settings |

Run samples from the repository root using the .NET 10 SDK. Samples are console applications so they can be evaluated without choosing a desktop UI framework. Run any sample with `--help` for its arguments. Measurement samples wait for sensor warm-up, initialize calibration, and stop acquisition on exit or Ctrl+C. Exit codes: 0 success, 1 failure or no data, 2 invalid arguments, 130 cancelled.
