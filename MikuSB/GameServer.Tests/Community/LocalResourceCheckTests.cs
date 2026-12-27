using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.GameServer.Server.CallGS.Handlers.Misc;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

[Collection("Offline progress")]
public sealed class LocalResourceCheckTests : IDisposable
{
    private const string Daily = "activity/sign/signday.json";
    private const string Manifest = "checks.json";
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("MikuSB-checks-");
    private string Root => folder.FullName;

    private static string Resources([CallerFilePath] string source = "")
    {
        for (var dir = new FileInfo(source).Directory; dir != null; dir = dir.Parent)
        {
            var root = Path.Combine(dir.FullName, "Server", "Resources");
            if (File.Exists(Path.Combine(root, Manifest))) return root;
        }
        throw new DirectoryNotFoundException("Expected Server/Resources for local resource checks.");
    }

    private void Write(string name, string value, bool bom = false)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value, new UTF8Encoding(bom));
    }

    public void Dispose() => folder.Delete(true);

    [Fact]
    public void Reviewed_snapshot_still_matches_all_399_and_sends_no_client_response()
    {
        Assert.Equal("本地资源表 399/399 通过，跳过 2 份可选测试表。", LocalResourceCheck.Inspect(Resources()));
        Assert.Empty(new LocalDiagnostics().ResponseApi("do_server_file_check"));
    }

    [Fact]
    public void Well_formed_edits_and_missing_rows_are_visible_separately_from_bad_json()
    {
        Write(Manifest, """[{"file":"checks.txt"},{"file":"activity/sign/signday.txt"}]""");
        var original = File.ReadAllText(Path.Combine(Resources(), Daily));
        Write(Daily, original);
        var before = LocalResourceCheck.Inspect(Root);
        Assert.Contains("2/2", before);
        Assert.Contains("checks.json 与离线基线不同", before);
        Assert.DoesNotContain("内容与离线基线不同", before);
        var rows = JsonNode.Parse(original)!.AsArray();
        rows.RemoveAt(0);
        foreach (var edited in new[] { original.Replace("2000", "2001"), rows.ToJsonString(), "[]" })
        {
            Write(Daily, edited);
            var summary = LocalResourceCheck.Inspect(Root);
            Assert.StartsWith("本地资源表格式 2/2", summary);
            Assert.Contains("格式通过但内容与离线基线不同的表共 1 份", summary);
            Assert.Contains(Daily, summary);
            Assert.DoesNotContain("格式错误", summary);
        }
        Write(Daily, original, bom: true);
        Assert.Contains("格式通过但内容", LocalResourceCheck.Inspect(Root));
        foreach (var malformed in new[] { "", "[{", "{}", "[1]", "[null]" })
        {
            Write(Daily, malformed);
            var summary = LocalResourceCheck.Inspect(Root);
            Assert.Contains("1/2", summary);
            Assert.Contains("格式错误的表共 1 份", summary);
            Assert.DoesNotContain("格式通过但内容", summary);
        }
        File.Delete(Path.Combine(Root, Daily));
        Assert.Contains("缺失或无法读取的表共 1 份", LocalResourceCheck.Inspect(Root));
    }

    [Fact]
    public void Deleting_one_required_manifest_entry_cannot_hide_the_omission()
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(Resources(), Manifest)))!.AsArray();
        var daily = manifest.Single(row => row!.AsObject().Single().Value!.GetValue<string>() == "activity/sign/signday.txt");
        manifest.Remove(daily);
        Write(Manifest, manifest.ToJsonString());
        var report = LocalResourceCheck.Inspect(Root);
        Assert.Contains("1/398", report);
        Assert.Contains("未列入当前清单的表共 1 份，包括 " + Daily, report);
        Assert.Contains("缺失或无法读取的表共 397 份", report);
        Assert.Contains("跳过 2 份", report);
    }

    [Fact]
    public void Custom_manifest_handles_missing_present_and_malformed_optional_tables()
    {
        Write(Manifest, """
            [{"f":"checks.txt"},{"f":"custom.txt"},{"f":"custom.txt"},{"f":"shop/test_goods.txt"},
             {"f":"shop/test_shop_tab.txt"},{"f":"../outside.txt"},{"f":false}]
            """, bom: true);
        Write("custom.json", "[{}]", bom: true);
        var report = LocalResourceCheck.Inspect(Root);
        Assert.Contains("2/2 通过，跳过 2 份", report);
        Assert.Contains("2 个无效条目", report);
        Assert.DoesNotContain("outside", report);
        Assert.Contains("1 份表没有离线基线，仅检查格式", report);
        Write("shop/test_goods.json", "[]");
        Write("shop/test_shop_tab.json", "null");
        report = LocalResourceCheck.Inspect(Root);
        Assert.Contains("3/4 通过，跳过 0 份", report);
        Assert.Contains("格式错误的表共 1 份，包括 shop/test_shop_tab.json", report);
        Assert.Contains("2 份表没有离线基线，仅检查格式", report);
    }

    [Fact]
    public async Task Concurrent_checks_share_the_cache_and_manual_refresh_or_root_change_sees_new_data()
    {
        var previous = ConfigManager.Config.Path.ResourcePath;
        try
        {
            ConfigManager.Config.Path.ResourcePath = Root;
            Write(Manifest, """[{"f":"custom.txt"}]""");
            Write("custom.json", "[]");
            var checks = new Task<string>[24];
            Parallel.For(0, checks.Length, i => checks[i] = LocalResourceCheck.Run());
            Assert.All(checks, task => Assert.Same(checks[0], task));
            Assert.Contains("1/1", await checks[0]);
            Write("custom.json", "[");
            Assert.Same(checks[0], LocalResourceCheck.Run());
            Assert.Contains("0/1", await LocalResourceCheck.Run(refresh: true));
            Write("custom.json", "[{}]");
            Assert.Contains("1/1", await LocalResourceCheck.Run(refresh: true));
            ConfigManager.Config.Path.ResourcePath = Path.Combine(Root, "another-root");
            Assert.Contains("清单缺失", await LocalResourceCheck.Run());
        }
        finally { ConfigManager.Config.Path.ResourcePath = previous; }
    }
}
