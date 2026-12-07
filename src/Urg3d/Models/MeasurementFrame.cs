namespace Urg3d.Models;

/// <summary>A sensor frame assembled from its interlaced lines.</summary>
/// <param name="FrameNumber">Wrapping sensor frame counter.</param>
/// <param name="IsComplete">True when every field contains core lines 0–35 without duplicates; optional boundary line 36 is retained.</param>
/// <param name="Lines">Owned, read-only line collection in arrival order.</param>
public sealed record MeasurementFrame(byte FrameNumber, bool IsComplete, IReadOnlyList<MeasurementLine> Lines);

/// <summary>Bounded frame assembly that preserves partial frames and identifies missing or duplicate lines.</summary>
public sealed class FrameAssembler
{
    private readonly InterlaceSettings settings;
    private readonly List<MeasurementLine> lines = new();
    private readonly HashSet<(byte, byte, ushort)> keys = new();
    private bool duplicate;
    private byte? frame;

    /// <summary>Creates an assembler for a fixed acquisition interlace configuration.</summary>
    /// <param name="settings">Expected horizontal and vertical interlace counts.</param>
    public FrameAssembler(InterlaceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Horizontal is < 1 or > Urg3dClient.MaxHorizontalInterlace || settings.Vertical is < 1 or > Urg3dClient.MaxVerticalInterlace)
            throw new ArgumentOutOfRangeException(nameof(settings));
        this.settings = settings;
    }

    /// <summary>Adds a line and returns the preceding frame when the counter changes.</summary>
    /// <param name="line">Next line in arrival order; timestamps need not be monotonic.</param>
    /// <returns>The preceding frame, or null while the current frame continues.</returns>
    public MeasurementFrame? Add(MeasurementLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.HorizontalField >= settings.Horizontal || line.VerticalField >= settings.Vertical ||
            line.VerticalInterlace != settings.Vertical || line.LineNumber > 36)
            throw new Urg3dProtocolException("Line metadata does not match the frame configuration.");
        MeasurementFrame? completed = frame is not null && frame != line.FrameNumber ? Flush() : null;
        frame = line.FrameNumber;
        if (!keys.Add((line.HorizontalField, line.VerticalField, line.LineNumber))) duplicate = true;
        else lines.Add(line);
        return completed;
    }

    /// <summary>Returns the buffered frame, including an incomplete trailing frame, and clears the assembler.</summary>
    public MeasurementFrame? Flush()
    {
        if (frame is null) return null;
        bool complete = !duplicate;
        for (byte h = 0; h < settings.Horizontal; h++)
            for (byte v = 0; v < settings.Vertical; v++)
                for (ushort line = 0; line < 36; line++) complete &= keys.Contains((h, v, line));
        var result = new MeasurementFrame(frame.Value, complete, Array.AsReadOnly(lines.ToArray()));
        lines.Clear(); keys.Clear(); frame = null; duplicate = false;
        return result;
    }
}
