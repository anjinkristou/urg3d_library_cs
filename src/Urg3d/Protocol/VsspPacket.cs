namespace Urg3d.Protocol;

internal sealed record VsspPacket(
    string Type, string Status, uint ReceivedTimeMs, uint SentTimeMs, byte[] Payload);
