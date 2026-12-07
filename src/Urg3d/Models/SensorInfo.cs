using System.Text;

namespace Urg3d.Models;

/// <summary>Immutable identification strings reported by a sensor's VER response.</summary>
/// <param name="Vendor">Reported vendor name.</param>
/// <param name="Product">Reported product model.</param>
/// <param name="SerialNumber">Reported device serial number.</param>
/// <param name="FirmwareVersion">Reported firmware string, without normalization.</param>
/// <param name="ProtocolVersion">Reported protocol string, not a compatibility guarantee.</param>
public sealed record SensorInfo(
    string Vendor, string Product, string SerialNumber, string FirmwareVersion, string ProtocolVersion)
{
    internal static SensorInfo Parse(ReadOnlySpan<byte> payload)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in Encoding.ASCII.GetString(payload).TrimEnd('\0').Split('\n'))
        {
            int separator = line.IndexOf(':');
            if (separator > 0)
                fields[line[..separator]] = line[(separator + 1)..].TrimEnd('\r');
        }
        string Required(string key) => fields.TryGetValue(key, out string? value) && value.Length > 0
            ? value : throw new Urg3dProtocolException($"Missing sensor information field: {key}.");
        return new(Required("vend"), Required("prod"), Required("seri"), Required("firm"), Required("prot"));
    }
}
