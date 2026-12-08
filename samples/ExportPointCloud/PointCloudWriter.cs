using System.Buffers.Binary;
using System.Text;
using Urg3d.Models;

/// <summary>Writes one frame as binary PLY or PCD: x, y, z in metres, intensity, echo index, range in metres and an RGB color by range.</summary>
// Range is the last scalar field, so CloudCompare shows it when the file opens.
internal static class PointCloudWriter
{
    // Range colors: blue (0 m) through green to red (10 m and beyond), as in the PointCloudViewer sample.
    private const double ColorRangeM = 10;

    internal static void Write(string path, MeasurementFrame frame, string comment)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        if (Path.GetExtension(path).Equals(".ply", StringComparison.OrdinalIgnoreCase)) WritePly(file, frame, comment);
        else WritePcd(file, frame, comment);
    }

    internal static bool IsSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ply" or ".pcd";

    internal static void WritePly(Stream stream, MeasurementFrame frame, string comment)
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
        Span<byte> record = stackalloc byte[24];
        foreach (var p in points)
        {
            Common(record, p);
            int rgb = Color(p.RangeM);
            record[21] = (byte)(rgb >> 16);
            record[22] = (byte)(rgb >> 8);
            record[23] = (byte)rgb;
            stream.Write(record);
        }
    }

    internal static void WritePcd(Stream stream, MeasurementFrame frame, string comment)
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
        Span<byte> record = stackalloc byte[25];
        foreach (var p in points)
        {
            Common(record, p);
            BinaryPrimitives.WriteInt32LittleEndian(record[21..], Color(p.RangeM)); // PCL packs 0x00RRGGBB into a float field
            stream.Write(record);
        }
    }

    // Points with a measured range; spots without a return carry none.
    private static List<MeasurementPoint> Points(MeasurementFrame frame) =>
        [.. frame.Lines.SelectMany(line => line.Points).Where(p => p.RangeM > 0)];

    private static void Header(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text.ReplaceLineEndings("\n")));

    // x, y, z and intensity as little-endian floats, the echo index, then the range.
    private static void Common(Span<byte> record, MeasurementPoint p)
    {
        BinaryPrimitives.WriteSingleLittleEndian(record, (float)p.X);
        BinaryPrimitives.WriteSingleLittleEndian(record[4..], (float)p.Y);
        BinaryPrimitives.WriteSingleLittleEndian(record[8..], (float)p.Z);
        BinaryPrimitives.WriteSingleLittleEndian(record[12..], p.Intensity ?? 0);
        record[16] = (byte)p.EchoIndex;
        BinaryPrimitives.WriteSingleLittleEndian(record[17..], (float)p.RangeM);
    }

    private static int Color(double rangeM)
    {
        double t = Math.Clamp(rangeM / ColorRangeM, 0, 1);
        return (int)(255 * t) << 16 | (int)(255 * (1 - Math.Abs(2 * t - 1))) << 8 | (int)(255 * (1 - t));
    }
}
