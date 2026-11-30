using System.Text;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>The refusal code of a refused device request goes into the last error of the PC.</summary>
public class DeviceRefusalTests
{
    [Theory]
    [InlineData("""{"error":"time","message":"Die Signatur dieser Geräte-Anfrage ist nicht gültig."}""", "time")]
    [InlineData("""{"error":"unknownDevice","message":"x"}""", "unknownDevice")]
    [InlineData("""{"message":"x","error":"replayed"}""", "replayed")]
    [InlineData("""{"error":"signature"}""", "signature")]
    public void A_server_refusal_gives_its_code(string body, string expected)
    {
        Assert.Equal(expected, DeviceRefusal.Code(Encoding.UTF8.GetBytes(body)));
        Assert.Equal($"The server answered HTTP 401 ({expected}).", DeviceRefusal.Describe(401, Encoding.UTF8.GetBytes(body)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>502 Bad Gateway</body></html>")]
    [InlineData("""["time"]""")]
    [InlineData("""{"message":"x"}""")]
    [InlineData("""{"error":42}""")]
    [InlineData("""{"error":""}""")]
    [InlineData("""{"error":"time\nNEW LINE"}""")]
    [InlineData("""{"error":"<b>x</b>"}""")]
    [InlineData("""{"error":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""")]
    [InlineData("""{"error":"time" """)]
    public void Another_body_gives_no_code(string body)
    {
        Assert.Null(DeviceRefusal.Code(Encoding.UTF8.GetBytes(body)));
        Assert.Equal("The server answered HTTP 401.", DeviceRefusal.Describe(401, Encoding.UTF8.GetBytes(body)));
    }

    [Fact]
    public void A_large_body_gives_no_code()
    {
        var body = Encoding.UTF8.GetBytes("""{"error":"time","pad":" """ + new string('x', 5000) + "\"}");
        Assert.Null(DeviceRefusal.Code(body));
    }
}
