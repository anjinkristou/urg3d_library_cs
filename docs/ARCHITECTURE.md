# Architecture

`Urg3dClient` owns connection lifetime, calibration and acquisition state, and serializes commands. `Transport` owns the per-session receive loop (`SensorSession`), which talks to a link: `TcpLink` for the sensor over TCP, optionally recording, or `PlaybackLink` for a recording. `Recording` holds the address options, the recording file format, its index and the playback link; replay plugs in under the session: replies go through the receive loop, and replayed measurements go into the same bounded queue under the same error and overflow rules, so decoding and frames take the same path as live. `Protocol` reads and validates wire packets without depending on sockets. `Models` contains public immutable results.

The reader requires a VSSP marker at each packet boundary and closes the session on malformed packets instead of attempting speculative resynchronization. Packet lengths are bounded to 16384 bytes, matching the reference library. Header fields are decoded explicitly at offsets 12 (header length), 14 (packet length), 16 and 20 (timestamps). Extended header bytes are skipped.

`VER` decoding follows upstream `highBlockingGetSensorVersion`.

## Receive loop

Each session has exactly one background reader. Commands are serialized by the client; a response is matched by packet type (the first three command characters) and its command echo, as in upstream `highBlockingCommand`. A non-`000` response status raises `Urg3dSensorException` and leaves the session open. Unrelated packets are ignored.

`_ro`, `_ri` and `_ax` packets go to a bounded queue only while acquisition is active. Overflow fails the session with an `IOException` instead of silently dropping data. Stopping completes the queue before sending the stop commands, so packets that arrive while the sensor stops are discarded rather than overflowing it. During acquisition, `ERR`/`_er` packets with a `0xx` status are delivered as `SensorNotification`; any other `ERR`/`_er` packet, a timeout, cancellation of an active command or a malformed packet closes the session.

## Measurements

`InitializeAsync` reads interlace counts, the horizontal ratio table (`GET:tblh`) and one vertical table per REM field (`GET:tvNN`). It does not use VSSP 2.3 specification queries. Line decoding follows the VSSP 2.1 range header (20 or 24 bytes) and index layout used by upstream `setCommonMeasurementData`; each YVT-35LX line carries 74 spots with up to four echoes each. Ranges are metres, angles radians, and XYZ uses the upstream axes: `x = r·cos v·cos h`, `y = r·cos v·sin h`, `z = r·sin v`.

Line decoding is separate from frame assembly. `FrameAssembler` groups lines by sensor frame counter and reports a frame complete when every horizontal × vertical field contains lines 0–35 without duplicates; the optional line 36 is retained. Timestamps are kept raw: they wrap and can reset under PPS, so ordering never depends on them. All results use owned buffers; pooling is deferred until profiling justifies explicit lifetime contracts.
