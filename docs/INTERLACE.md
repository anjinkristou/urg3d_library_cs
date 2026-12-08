# Point density and interlace

[Documentation home](../README.md) · [Getting started](GETTING-STARTED.md) · [API guide](API.md)

A YVT-35LX scans a 210° × 40° field 20 times per second. **Interlace** makes the sensor shift its measurement positions slightly from one scan to the next, so that successive scans fill the gaps between each other's points. Up to 20 shifted scans horizontally and 10 vertically are combined, so one frame can hold **200 times as many points** as a single scan: from about 2,700 to more than 530,000 points.

![The same room scanned by a YVT-35LX-FK at six interlace settings, from 1×1 to 20×10](images/interlace.gif)

*One room at six interlace settings, seen in the [PointCloudViewer sample](../samples/README.md) and colored by range (blue near, red 10 m and beyond). The sensor and the viewpoint do not move.*

## Measured on a YVT-35LX-FK

| Interlace (horizontal × vertical) | Lines per frame | Points per frame, this scene | New full frame every | Density compared with 1×1 |
| --- | ---: | ---: | ---: | ---: |
| 1 × 1 | 36 | 2,682 | 0.05 s (20 per second) | 1× |
| 2 × 2 | 146 | 10,864 | 0.20 s (5 per second) | 4× |
| 4 × 2 | about 289 | 21,602 | 0.41 s | 8× |
| 5 × 5 | 905 | 67,403 | 1.27 s | 25× |
| 10 × 5 | about 1,803 | 134,317 | 2.54 s | 50× |
| 20 × 10 | about 7,208 | 536,348 | 10.1 s | 200× |

*Measured with this library on a YVT-35LX-FK, firmware 443. Each line holds 74 spots. "Points" counts every echo the sensor returned, as the viewer's status bar shows: spots with no return are not counted, and spots with several echoes count once per echo, so the number depends on the scene. Frame times are the start-to-start time of consecutive complete frames, from the sensor's own timestamps. The manufacturer's specification gives 2,590 spots or more at 20 frames per second without interlace, and 518,000 spots or more at 0.1 frames per second at 20 × 10.*

The sensor always measures at the same rate, about 710 lines (52,500 spots) per second. Interlace does not add data: it decides how the measurements are spread between **detail** and **refresh rate**. At 1×1 you get a coarse picture of the whole field 20 times per second. At 20×10 you get a fine picture every 10 seconds. Because the data rate stays the same, a higher setting needs no more network bandwidth, processing or queue capacity than 1×1.

## The six settings side by side

![The six interlace settings side by side](images/interlace-comparison.png)

<details>
<summary>Full-size screenshots</summary>

| | |
| --- | --- |
| ![Interlace 1×1: 2,682 points](images/interlace-1x1.png) 1 × 1 | ![Interlace 2×2: 10,864 points](images/interlace-2x2.png) 2 × 2 |
| ![Interlace 4×2: 21,602 points](images/interlace-4x2.png) 4 × 2 | ![Interlace 5×5: 67,403 points](images/interlace-5x5.png) 5 × 5 |
| ![Interlace 10×5: 134,317 points](images/interlace-10x5.png) 10 × 5 | ![Interlace 20×10: 536,348 points](images/interlace-20x10.png) 20 × 10 |

</details>

## Choosing a setting

| Use | Suggested start | Why |
| --- | --- | --- |
| Moving vehicles, people or obstacle detection | 1 × 1 | A complete, current picture every 50 ms |
| Slow-moving scenes, such as a vehicle at walking speed | 2 × 2 or 4 × 2 | 4 to 8 times the detail, refreshed several times per second |
| Static scenes with fine detail: shelves, rooms, structures | 5 × 5 to 10 × 5 | Small objects and edges become visible within a few seconds |
| Mapping and surveying from a still position | 20 × 10 | The densest cloud the sensor can produce, in about 10 seconds |

> [!TIP]
> Anything that moves during a frame is drawn at several positions, because each part of the frame is measured at a different time. If the sensor or the scene moves, use a lower setting, or use the timestamps of each line (`HeadTimestampMs`, `TailTimestampMs`) to correct for the motion.

## Set it from your application

```csharp
using Urg3d;

await using var sensor = new Urg3dClient();
await sensor.ConnectAsync("192.168.0.10");
await sensor.WaitUntilReadyAsync();
await sensor.InitializeAsync();

var original = await sensor.GetInterlaceAsync();
await sensor.SetInterlaceAsync(horizontal: 10, vertical: 5); // reloads the angle tables for the new setting
await sensor.StartAsync();

await foreach (var frame in sensor.ReadFramesAsync())
{
    if (!frame.IsComplete) continue; // the first frame usually starts part-way through
    int points = frame.Lines.Sum(line => line.Points.Count);
    Console.WriteLine($"Frame {frame.FrameNumber}: {frame.Lines.Count} lines, {points} points");
    break;
}

await sensor.StopAsync();
await sensor.SetInterlaceAsync(original.Horizontal, original.Vertical);
```

- Horizontal interlace takes values from 1 to 20 and vertical from 1 to 10; other values throw `ArgumentOutOfRangeException`. If the sensor refuses a setting, `Urg3dSensorException` is thrown and the client stays usable.
- Change the interlace only while acquisition is stopped.
- `ReadFramesAsync` assembles the lines of all the shifted scans into one `MeasurementFrame`. Use `ReadLinesAsync` instead to process each line as it arrives, for example to update a display progressively, as the viewer does.

> [!IMPORTANT]
> The setting is stored on the sensor and stays in effect for the next application that connects. Restore the original value when you are done, as the samples do.

## Try it yourself

- **With a sensor:** run the viewer (`dotnet run --project samples/PointCloudViewer -c Release`), connect, choose **Horizontal** and **Vertical**, and click **Apply interlace**. Or read assembled frames from the command line: `dotnet run --project samples/InterlaceFrames -c Release -- 192.168.0.10 10 5 3`.
- **In your own tools:** [download the point clouds](SAMPLE-DATA.md) of this room at five settings, as PLY and PCD, for CloudCompare, Open3D or PCL.
- **Without a sensor:** the [demo recording](TRY-WITHOUT-A-SENSOR.md) contains 1×1 and 2×2 data, so you can switch between those two settings in the viewer.
