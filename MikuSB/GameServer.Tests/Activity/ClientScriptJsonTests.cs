using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Server.CallGS;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

public sealed class ClientScriptJsonTests
{
    [Theory]
    [InlineData("{}", "{}")]
    [InlineData("""{"\u83dc\u5355":"\u5361\u6c60"}""", """{"菜单":"卡池"}""")]
    [InlineData("""["\uD83D\uDE80\u604B","\\u4e00","\u003c\u0026\u003e"]""", """["🚀恋","\\u4e00","<&>"]""")]
    [InlineData("""["\u0022\u005C\/\u0008\u000C\u000A\u000D\u0009"]""", """["\"\\/\b\f\n\r\t"]""")]
    [InlineData("""["\\\u4E00","\\\u005cu4e00","\\\\/","\\\/"]""", """["\\一","\\\\u4e00","\\\\/","\\/"]""")]
    [InlineData("""[1,null,{"13":"\u4E2D\u6587", "s":"\u0000\u001a"}]""", """[1,null,{"13":"中文", "s":"\u0000\u001a"}]""")]
    public void ScriptStringsKeepTheirValue(string raw, string expected)
    {
        var actual = ClientScriptJson.ForLua(raw);
        Assert.Equal(expected, actual);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(raw),JsonNode.Parse(actual)));
        Assert.Equal(actual, ClientScriptJson.ForLua(actual));
    }

    [Fact]
    public void QuotedLabelsAndLiteralSequencesSurviveTransport()
    {
        const string label = "任务「卡池」\n选择 \"2\"，文件 \\u005c 目录 \\ 背景 🐾";
        string encoded = JsonSerializer.Serialize(new { label });
        string converted = ClientScriptJson.ForLua(encoded);
        Assert.Contains("任务「卡池」", converted);
        Assert.Contains("🐾", converted);
        Assert.Equal(label, JsonNode.Parse(converted)!["label"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"id":1,"nStar":7,"title":"原生入口"}""")]
    [InlineData("""{"s":"\\u4e00"}""")]
    [InlineData("""["\uD800","\uDE00","\u0000"]""")]
    [InlineData("""["\u", "\u12xx", "\ud9a1\u", "\UD123"]""")]
    public void UnchangedWhenNothingCanBeConverted(string value) => Assert.Same(value, ClientScriptJson.ForLua(value));
}
