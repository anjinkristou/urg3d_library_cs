using System.Globalization;
using Urg3d.Models;

namespace Urg3d.Tests;

// The C++ reference library's output for the first two lines of each range capture.
internal static class NativeReference
{
    internal static void AssertMatches(MeasurementFrame frame, string settings)
    {
        var expected = File.ReadAllLines(FixtureSensor.Fixture($"yvt35lx-fk-443-native-{settings}.csv"));
        var actual = frame.Lines.Take(2).SelectMany((line, index) => line.Points.Select(p => (index, p))).ToArray();
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            double[] row = expected[i].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            var (index, p) = actual[i];
            Assert.Equal(new[] { row[0], row[1], row[2], row[9] }, new double[] { index, p.SpotIndex, p.EchoIndex, p.Intensity!.Value });
            double[] values = { p.X, p.Y, p.Z, p.RangeM, p.HorizontalRad, p.VerticalRad };
            for (int k = 0; k < values.Length; k++) Assert.Equal(row[3 + k], values[k], 1e-12);
        }
    }
}
