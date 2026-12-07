# SensorInfo

Reads the sensor's information using the VSSP `VER` command.

From the repository root:

```powershell
dotnet run --project samples/SensorInfo -- --help
dotnet run --project samples/SensorInfo -- 192.168.0.10 10940
```

Replace the example address with the configured sensor address. Port is optional and defaults to `10940`. Ctrl+C cancels the operation. The sample uses the default five-second timeout for each active operation.

Output fields are vendor, product, serial, firmware and protocol. No scanning or configuration command is sent. See [compatibility](../../docs/COMPATIBILITY.md) for tested devices.

| Exit code | Meaning |
| --- | --- |
| 0 | Information read successfully, or help displayed |
| 1 | Connection, timeout, protocol or sensor error |
| 2 | Invalid command-line arguments |
| 130 | Cancelled by the user |

See [network setup](../../docs/GETTING-STARTED.md) and [troubleshooting](../../docs/TROUBLESHOOTING.md).
