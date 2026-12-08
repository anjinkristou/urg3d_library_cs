using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Text;
using Urg3d.Models;

namespace Urg3d.Protocol;

internal sealed record Calibration(double[] HorizontalRatios, double[][] VerticalAngles, int HorizontalInterlace = 1);

internal static class MeasurementDecoder
{
    internal const int SpotsPerLine = 74;
    internal static double[] ParseTable(ReadOnlyMemory<byte> payload, bool vertical)
    {
        string text = Encoding.ASCII.GetString(payload.Span).TrimEnd('\0', '\r', '\n');
        int start = text.IndexOf('\n');
        if (start < 0) throw new Urg3dProtocolException("Angle table has no command echo.");
        string[] entries = text[(start + 1)..].Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length != SpotsPerLine) throw new Urg3dProtocolException($"Expected {SpotsPerLine} angle-table entries; received {entries.Length}.");
        var result = new double[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i].Length != 4 || !ushort.TryParse(entries[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
                throw new Urg3dProtocolException("Invalid hexadecimal angle-table entry.");
            result[i] = raw / 65535.0 * (vertical ? Math.Tau : 1);
        }
        return result;
    }

    internal static MeasurementLine DecodeLine(VsspPacket packet, Calibration calibration)
    {
        ReadOnlySpan<byte> b = packet.Payload.Span;
        Require(b.Length >= 20, "Truncated range header.");
        int header = U16(b, 0);
        Require(header is 20 or 24, "Unsupported VSSP 2.1 range header length.");
        Require(b.Length >= header + 4, "Truncated range index header.");
        uint head = U32(b, 2), tail = U32(b, 6);
        short headAngle = BinaryPrimitives.ReadInt16LittleEndian(b[10..]);
        short tailAngle = BinaryPrimitives.ReadInt16LittleEndian(b[12..]);
        byte frame = b[14], field = b[15];
        ushort line = U16(b, 16), startSpot = U16(b, 18);
        byte verticalField = header == 20 ? (byte)0 : b[20];
        byte verticalInterlace = header == 20 ? (byte)1 : b[21];
        Require(line <= 36 && field < Urg3dClient.MaxHorizontalInterlace, "Invalid line or horizontal field index.");
        Require(verticalInterlace == calibration.VerticalAngles.Length && verticalField < verticalInterlace,
            "Measurement interlace does not match loaded calibration; stop and initialize again.");
        int indexLength = U16(b, header), spots = U16(b, header + 2);
        Require(spots > 0 && startSpot + spots <= SpotsPerLine, "Invalid spot interval.");
        int minimumIndex = 4 + 2 * (spots + 1);
        Require(indexLength >= minimumIndex && header + indexLength <= b.Length, "Invalid range index length.");
        int dataStart = header + indexLength;
        int stride = packet.Type == "_ri" ? 4 : 2;
        int echoes = U16(b, header + 4 + spots * 2);
        Require(U16(b, header + 4) == 0 && echoes <= spots * 4 && dataStart + echoes * stride == b.Length,
            "Invalid echo data length or first index.");
        var points = new List<MeasurementPoint>(echoes);
        for (int spot = 0; spot < spots; spot++)
        {
            int first = U16(b, header + 4 + spot * 2), end = U16(b, header + 6 + spot * 2);
            Require(first <= end && end <= echoes && end - first <= 4, "Invalid echo index sequence.");
            int absoluteSpot = startSpot + spot;
            double horizontal = (headAngle + (tailAngle - headAngle) * calibration.HorizontalRatios[absoluteSpot]) / 65535.0 * Math.Tau;
            double vertical = calibration.VerticalAngles[verticalField][absoluteSpot];
            if (vertical > Math.PI) vertical -= Math.Tau;
            // The echoes of a spot share its direction.
            var (sinVertical, cosVertical) = Math.SinCos(vertical);
            var (sinHorizontal, cosHorizontal) = Math.SinCos(horizontal);
            for (int echo = first; echo < end; echo++)
            {
                int offset = dataStart + echo * stride;
                double range = U16(b, offset) / 1000.0;
                ushort? intensity = stride == 4 ? U16(b, offset + 2) : null;
                points.Add(new(absoluteSpot, echo - first, range, intensity, horizontal, vertical,
                    range * cosVertical * cosHorizontal, range * cosVertical * sinHorizontal, range * sinVertical));
            }
        }
        // YVT-35LX has fewer than 256 spots; its reference path sends one complete line per packet.
        Require(startSpot == 0 && spots == SpotsPerLine, "Incomplete YVT measurement line.");
        return new(packet.Status, head, tail, frame, field, verticalField, verticalInterlace,
            line, spots, points.AsReadOnly());
    }

    internal static AuxiliaryBatch DecodeAuxiliary(VsspPacket packet)
    {
        ReadOnlySpan<byte> b = packet.Payload.Span;
        Require(b.Length >= 12, "Truncated auxiliary header.");
        int header = U16(b, 0);
        uint timestamp = U32(b, 2), mask = U32(b, 6);
        int count = b[10], interval = b[11], channels = BitOperations.PopCount(mask);
        Require(header >= 12 && header <= b.Length && b.Length == header + count * channels * 4,
            "Invalid auxiliary payload length.");
        var samples = new List<AuxiliarySample>(count);
        int offset = header;
        for (int i = 0; i < count; i++)
        {
            var values = new Dictionary<int, int>(channels);
            for (int bit = 31; bit >= 0; bit--)
                if ((mask & (1u << bit)) != 0)
                {
                    values[bit] = BinaryPrimitives.ReadInt32LittleEndian(b[offset..]);
                    offset += 4;
                }
            samples.Add(new(unchecked(timestamp + (uint)(i * interval)), new ReadOnlyDictionary<int, int>(values)));
        }
        return new(packet.Status, mask, samples.AsReadOnly());
    }

    private static ushort U16(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b[offset..]);
    private static uint U32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Urg3dProtocolException(message);
    }
}
