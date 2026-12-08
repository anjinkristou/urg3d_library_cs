using System.Text;

namespace Urg3d.Protocol;

internal sealed record VsspPacket(
    string Type, string Status, uint ReceivedTimeMs, ReadOnlyMemory<byte> Payload)
{
    internal static bool IsMeasurementType(string type) => type is "_ro" or "_ri" or "_ax";
    internal static bool IsNotificationType(string type) => type is "ERR" or "_er";
    internal bool IsMeasurement => IsMeasurementType(Type);
    internal bool IsNotification => IsNotificationType(Type);
    // Routine 0xx notifications (such as 021/022 timeouts) are reported and streaming goes on; others end the session.
    internal bool IsFatalNotification => IsNotification && (Status == "000" || Status[0] != '0');

    /// <summary>Whether this is the reply to command (without its LF): the same type, and a payload starting with its echo.</summary>
    internal bool Answers(string command) =>
        Type == command[..3] && Encoding.ASCII.GetString(Payload.Span).StartsWith(EchoOf(command), StringComparison.Ordinal);

    // VER answers with its vendor line and RST with an empty payload; other commands echo themselves.
    private static string EchoOf(string command) => command switch { "VER" => "vend:", "RST" => "", _ => command };
}
