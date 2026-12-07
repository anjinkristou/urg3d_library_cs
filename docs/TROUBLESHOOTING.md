# Troubleshooting

[Documentation home](../README.md) · [Report an issue](../SUPPORT.md)

| Symptom | Check | Next action |
| --- | --- | --- |
| No SDK found / compatible SDK not found | `dotnet --list-sdks` and `dotnet --info` | Install a stable .NET 10 SDK; a runtime installation is insufficient. Reopen the terminal. |
| Restore cannot reach NuGet | Proxy, DNS and configured package sources | Resolve network access or use your organization's approved feed. |
| TCP connection refused | Actual sensor address, port and power | Check configured port and close other sensor clients. |
| Connection timeout | Ethernet link, PC subnet, routing and firewall rules | Use `Test-NetConnection` for the configured endpoint. |
| TCP succeeds but VER times out | Endpoint protocol and competing clients | Confirm model/firmware and compare with the upstream information sample. |
| Invalid VSSP marker or length | Endpoint, stream contents and protocol version | Save the error and sanitized packet evidence; the session has closed. |
| Missing sensor information field | Incomplete or unexpected VER response | Record firmware/protocol and a sanitized response for review. |
| `ERR` / `_er` response | `PacketType`, `Status` and exception message | Include these in the issue report; reconnect before retrying. |
| `Connect to the sensor first` after a failed query | Prior cancellation/error closed the session | Call `ConnectAsync` again before a new query. |
| UI appears frozen | Synchronous waits in UI code | Use `await` and caller-owned cancellation tokens. |
| `Initialization requires a YVT-35LX using VSSP 2.1 or 2.2` | Reported product and protocol | Other models and protocol families are rejected rather than guessed. |
| `The sensor did not become ready` | Warm-up time after power-on | Allow up to 90 seconds; pass a longer `maximumWait` if needed. |
| `Measurement queue overflow` | Consumer speed and `queueCapacity` | Process lines faster (for example, write to a queue) or raise the capacity; reconnect before retrying. |
| `No measurement packet arrived before the stream timeout` | Acquisition state and operation timeout | Check that another client did not stop the sensor; reconnect. |
| `Stop acquisition and dispose its enumerator` | Calling commands while streaming | Finish or break the `await foreach`, or call `StopAsync`, first. |
| `Measurement interlace does not match loaded calibration` | Interlace changed by another client | Stop and call `InitializeAsync` again. |
| `SensorNotification` 021 or 022 while streaming | Normal sensor behavior | These are recoverable and also occur with the C++ reference library; streaming continues. |
| Frames reported `IsComplete = false` | Lines lost or acquisition started mid-frame | The first and last frames of a session are usually partial. |

## Collect useful diagnostics

Record `dotnet --info`, Windows version/architecture, repository commit or package version, exact command, exception type/message, sensor model and firmware/protocol if available. Note whether the upstream C++ sample works with the same setup. Replace serial numbers and network details with consistent redacted values before posting.

First establish why the session ended before adding retries. Longer timeouts can help investigate a slow response, but do not fix incorrect addressing or incompatible data.
