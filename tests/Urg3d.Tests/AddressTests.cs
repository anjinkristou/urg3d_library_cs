using Urg3d.Recording;

namespace Urg3d.Tests;

public sealed class AddressTests
{
    [Theory]
    [InlineData("192.168.0.10")]
    [InlineData("sensor.local")]
    [InlineData("[::1]")]
    [InlineData("fe80::1%3")]
    public void PlainHostsAreUnchanged(string host)
    {
        Assert.Equal(new SensorAddress(host, null, null, ReplayPace.Recorded, false), SensorAddress.Parse(host));
    }

    [Fact]
    public void LiveAddressWithRecording()
    {
        var address = SensorAddress.Parse(@"192.168.0.10?record=D:\runs");
        Assert.Equal("192.168.0.10", address.Host);
        Assert.Equal(@"D:\runs", address.RecordPath);
        Assert.Null(address.ReplayPath);
        Assert.Equal(@"D:\my runs", SensorAddress.Parse("h?record=D%3A%5Cmy%20runs").RecordPath);
    }

    [Fact]
    public void FileAddresses()
    {
        Assert.Equal(@"D:\runs\site a.urg3d", SensorAddress.Parse("file:///D:/runs/site%20a.urg3d").ReplayPath);
        Assert.Equal(@"D:\runs\a.urg3d", SensorAddress.Parse(@"file:D:\runs\a.urg3d").ReplayPath);
        var options = SensorAddress.Parse("file:runs/a.urg3d?pace=fast&loop=true");
        Assert.Equal(new SensorAddress(null, null, "runs/a.urg3d", ReplayPace.Fast, true), options);
        Assert.Equal("a.urg3d", SensorAddress.Parse("FILE:a.urg3d?pace=recorded&loop=false").ReplayPath);
    }

    [Theory]
    [InlineData("h?pace=fast", "pace")]
    [InlineData("h?loop=true", "loop")]
    [InlineData("file:a.urg3d?record=x", "record")]
    [InlineData("file:a.urg3d?pace=slow", "pace")]
    [InlineData("file:a.urg3d?loop=yes", "loop")]
    [InlineData("h?colour=red", "colour")]
    [InlineData("h?record=", "record")]
    [InlineData("h?record=a&record=b", "record")]
    [InlineData("h?record", "record")]
    [InlineData("file:", "file")]
    [InlineData("file:?loop=true", "file")]
    public void RejectsBadOptions(string address, string key)
    {
        var error = Assert.Throws<ArgumentException>(() => SensorAddress.Parse(address));
        Assert.Contains($"'{key}'", error.Message);
        Assert.Equal("host", error.ParamName);
    }
}
