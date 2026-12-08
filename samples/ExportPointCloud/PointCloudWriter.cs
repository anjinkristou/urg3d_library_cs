using System.Buffers.Binary;
using System.Text;
using Urg3d.Models;

/// <summary>Writes one frame as binary PLY or PCD: x, y, z in metres, intensity, echo index, range in metres and an RGB color by range.</summary>
// Range is the last scalar field, so CloudCompare shows it when the file opens.
internal static class PointCloudWriter
{
    // Range colors: blue (0 m) through green to red (10 m and beyond), as in the PointCloudViewer sample.
    private const double ColorRangeM = 10;

    /// <summary>Writes PLY or PCD by the file's extension and returns the number of points written.</summary>
    internal static int Write(string path, MeasurementFrame frame, string comment)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        return Path.GetExtension(path).ToLowerInvariant() is ".ply" ? WritePly(file, frame, comment) : WritePcd(file, frame, comment);
    }

    internal static bool IsSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ply" or ".pcd";

    internal static int WritePly(Stream stream, MeasurementFrame frame, string comment)
    {
        var points = Points(frame);
        Header(stream, $"""
            ply
            format binary_little_endian 1.0
            comment {comment}
            comment x forward (horizontal angle 0), z up, metres
            element vertex {points.Count}
            property float x
            property float y
            property float z
            property float intensity
            property uchar echo
            property float range
            property uchar red
            property uchar green
            property uchar blue
            end_header

            """);
        return Records(stream, points, packedRgb: false);
    }

    internal static int WritePcd(Stream stream, MeasurementFrame frame, string comment)
    {
        var points = Points(frame);
        Header(stream, $"""
            # .PCD v0.7 - {comment}
            VERSION 0.7
            FIELDS x y z intensity echo range rgb
            SIZE 4 4 4 4 1 4 4
            TYPE F F F F U F F
            COUNT 1 1 1 1 1 1 1
            WIDTH {points.Count}
            HEIGHT 1
            VIEWPOINT 0 0 0 1 0 0 0
            POINTS {points.Count}
            DATA binary

            """);
        return Records(stream, points, packedRgb: true);
    }

    // Points with a measured range; spots without a return carry none.
    private static List<MeasurementPoint> Points(MeasurementFrame frame) =>
        [.. frame.Lines.SelectMany(line => line.Points).Where(p => p.RangeM > 0)];

    private static void Header(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text.ReplaceLineEndings("\n")));

    // The color is three bytes in PLY; PCL packs 0x00RRGGBB into a four-byte float field.
    private static int Records(Stream stream, List<MeasurementPoint> points, bool packedRgb)
    {
        Span<byte> record = stackalloc byte[packedRgb ? 25 : 24];
        foreach (var p in points)
        {
            BinaryPrimitives.WriteSingleLittleEndian(record, (float)p.X);
            BinaryPrimitives.WriteSingleLittleEndian(record[4..], (float)p.Y);
            BinaryPrimitives.WriteSingleLittleEndian(record[8..], (float)p.Z);
            BinaryPrimitives.WriteSingleLittleEndian(record[12..], p.Intensity ?? 0);
            record[16] = (byte)p.EchoIndex;
            BinaryPrimitives.WriteSingleLittleEndian(record[17..], (float)p.RangeM);
            int rgb = Color(p.RangeM);
            if (packedRgb) BinaryPrimitives.WriteInt32LittleEndian(record[21..], rgb);
            else { record[21] = (byte)(rgb >> 16); record[22] = (byte)(rgb >> 8); record[23] = (byte)rgb; }
            stream.Write(record);
        }
        return points.Count;
    }

    private static int Color(double rangeM)
    {
        double t = Math.Clamp(rangeM / ColorRangeM, 0, 1);
        return (int)(255 * t) << 16 | (int)(255 * (1 - Math.Abs(2 * t - 1))) << 8 | (int)(255 * (1 - t));
    }
}
