# Sample point clouds

[Documentation home](../README.md) · [Point density and interlace](INTERLACE.md) · [Examples](../samples/README.md)

Real data from a YVT-35LX-FK, to inspect in the point cloud tools you already use. The same room was captured at five interlace settings, from the fastest, sparsest frame to the densest the sensor can produce. Each capture is one complete frame, saved in two formats:

- **PLY** (`.ply`) opens in almost any 3D viewer: [CloudCompare](https://www.cloudcompare.org/), [MeshLab](https://www.meshlab.net/), Open3D, Blender and many others.
- **PCD** (`.pcd`) is the [Point Cloud Library](https://pointclouds.org/) format, for robotics, AGV and AMR development and for your own perception algorithms. Open3D and CloudCompare read it too.

**[Download all files from the release page](https://github.com/anjinkristou/urg3d_library_cs/releases/tag/sample-point-clouds)**, or pick one below.

## Files

| Density | Interlace | Points | New frame every | PLY | PCD |
| --- | --- | ---: | ---: | --- | --- |
| Lowest | 1 × 1 | 2,666 | 0.05 s | [0.06 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-1x1.ply) | [0.07 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-1x1.pcd) |
| Low | 2 × 2 | 10,773 | 0.20 s | [0.26 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-2x2.ply) | [0.27 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-2x2.pcd) |
| Medium | 5 × 5 | 66,895 | 1.27 s | [1.6 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-5x5.ply) | [1.7 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-5x5.pcd) |
| High | 10 × 5 | 133,033 | 2.54 s | [3.2 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-10x5.ply) | [3.3 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-10x5.pcd) |
| Highest | 20 × 10 | 531,763 | 10.1 s | [12.8 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-20x10.ply) | [13.3 MB](https://github.com/anjinkristou/urg3d_library_cs/releases/download/sample-point-clouds/yvt-35lx-fk-interlace-20x10.pcd) |

![The same room at six interlace settings, from 1×1 to 20×10](images/interlace-comparison.png)

*The scene in the files, shown in the PointCloudViewer sample. The pictures were taken in the same session at the same sensor position; the files hold their own frames of it.*

## What the files contain

| Field | Type | Meaning |
| --- | --- | --- |
| `x`, `y`, `z` | float | Position in metres, in the sensor's frame: the sensor is at the origin, x points to horizontal angle 0 (straight ahead), z points up |
| `intensity` | float | Strength of the returned signal (raw sensor value). It depends on the material and on distance |
| `echo` | uchar | 0 for the first return of a laser pulse, 1 to 3 for further returns, for example through glass, foliage or past an edge |
| `range` | float | Distance from the sensor in metres |
| `red`, `green`, `blue` (PLY), `rgb` (PCD) | color | Range as a color, blue at 0 m through green to red at 10 m and beyond, as in the pictures |

- Captured with a YVT-35LX-FK, firmware 443, standing still indoors. Every echo the sensor returned is included and nothing is filtered or smoothed: this is the data your application receives.
- Each file holds one frame. Its header names the sensor model, firmware, interlace and capture time; there is no serial number.
- Both formats are binary little-endian. The PLY and PCD of one setting hold the same points.

## Open them

### CloudCompare

Drag a file into the window.

- **PCD:** opens directly, colored by range.
- **PLY:** an import dialog lists the fields. Click **Add all** next to **Scalar fields**, then **Apply**, to load intensity, echo and range as well.

In **Properties**, set **Colors** to **RGB** for the range colors, or to **Scalar field** and pick `intensity` to see surface materials. Reflective targets stand out at once. Use **Edit > Scalar fields > Filter by value** on `echo` to separate first and later returns.

### Open3D (Python)

```python
import open3d as o3d

cloud = o3d.io.read_point_cloud("yvt-35lx-fk-interlace-20x10.pcd")
print(cloud)  # PointCloud with 531763 points.
o3d.visualization.draw_geometries([cloud])

# The tensor API also reads intensity, echo and range.
t = o3d.t.io.read_point_cloud("yvt-35lx-fk-interlace-20x10.pcd")
intensity = t.point.intensity.numpy()
```

### PCL (C++)

```cpp
#include <pcl/io/pcd_io.h>
#include <pcl/point_types.h>

pcl::PointCloud<pcl::PointXYZI> cloud;
pcl::io::loadPCDFile("yvt-35lx-fk-interlace-5x5.pcd", cloud); // fields are matched by name; echo, range and rgb are skipped
```

## Make your own

The [ExportPointCloud sample](https://github.com/anjinkristou/urg3d_library_cs/blob/main/samples/ExportPointCloud/Program.cs) made these files. It sets the interlace, captures one complete frame, restores the original setting and writes PLY, PCD or both:

```powershell
dotnet run --project samples/ExportPointCloud -c Release -- 192.168.0.10 5 5 my-scene-5x5.ply my-scene-5x5.pcd
```

It also works on a recording, for example `"file:samples/recordings/demo.urg3d?loop=true"` with 1 1 or 2 2, so you can try it without a sensor.
