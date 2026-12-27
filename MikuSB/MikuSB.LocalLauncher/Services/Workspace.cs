using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Configuration;

namespace MikuSB.LocalLauncher.Services;

internal sealed record Preferences(
    int Game, bool Auto, int Login, int Http, int Proxy, bool Progressive, string GameAddress,
    string HttpAddress, string GamePath, string DatabasePath, string LogPath, bool LoginLoopback = true);

internal sealed class Workspace(string root)
{
    public string Root { get; } = Path.GetFullPath(root);
    public string Server { get; } = Path.Combine(root, "Server");
    public string Config => Path.Combine(Server, "Config", "Config.json");

    public string ResourcePath => Path.GetFullPath(Document()["Path"]?["ResourcePath"]?.GetValue<string>() ?? "Resources", Server);

    public static Workspace Locate()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current != null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "Server", "MikuSB.exe")))
                return new(current.FullName);
        return new(AppContext.BaseDirectory);
    }

    private JsonObject Document()
    {
        if (!File.Exists(Config)) throw new FileNotFoundException("找不到 Server\\Config\\Config.json，请检查本地目录。");
        var document = JsonNode.Parse(File.ReadAllText(Config), documentOptions: new()
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
        }) as JsonObject;
        if (document?["GameServer"] is not JsonObject || document["HttpServer"] is not JsonObject)
            throw new InvalidDataException("配置缺少 GameServer 或 HttpServer 节点。");
        return document;
    }

    public Preferences Read()
    {
        var doc = Document();
        var game = doc["GameServer"]!;
        var web = doc["HttpServer"]!;
        var proxy = doc["Proxy"];
        string Resolve(string path) => Path.GetFullPath(path, Server);
        var client = doc["Loader"]?["GamePath"]?.GetValue<string>();
        return new(
            game["Port"]?.GetValue<int>() ?? LocalEndpoint.DefaultGamePort,
            game["AutoPort"]?.GetValue<bool>() ?? true,
            web["HttpsPort"]?.GetValue<int>() ?? LocalEndpoint.DefaultLoginPort,
            web["Port"]?.GetValue<int>() ?? LocalEndpoint.DefaultHttpPort,
            proxy?["Enabled"]?.GetValue<bool>() == false ? 0 : proxy?["Port"]?.GetValue<int>() ?? LocalEndpoint.DefaultProxyPort,
            doc["ServerOption"]?["ProgressiveHouseForNewPlayers"]?.GetValue<bool>() ?? false,
            game["BindAddress"]?.GetValue<string>() ?? "127.0.0.1",
            web["BindAddress"]?.GetValue<string>() ?? "127.0.0.1",
            string.IsNullOrWhiteSpace(client) ? "" : Resolve(client),
            Resolve(doc["Path"]?["DatabasePath"]?.GetValue<string>() ?? "Config/Database"),
            Resolve(doc["Path"]?["LogPath"]?.GetValue<string>() ?? "Config/Logs"),
            doc["Loader"]?["UseLocalLoginProxy"]?.GetValue<bool>() ?? true);
    }

    public Preferences Save(int port, bool auto, bool loginLoopback)
    {
        var current = Read();
        if (!LocalEndpoint.ValidGamePort(port, current.Http, current.Proxy) || port == current.Login)
            throw new ArgumentException("请填写 1024–65535 内的游戏端口，避开登录、HTTP 与代理端口。");
        if (current.Game == port && current.Auto == auto && current.LoginLoopback == loginLoopback) return current;
        var doc = Document();
        doc["GameServer"]!["Port"] = port;
        doc["GameServer"]!["AutoPort"] = auto;
        doc["Loader"] ??= new JsonObject();
        doc["Loader"]!["UseLocalLoginProxy"] = loginLoopback;
        var temporary = Config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = doc.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default)
            {
                WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(temporary, json + Environment.NewLine, new UTF8Encoding(false));
            File.Replace(temporary, Config, null);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return Read();
    }

    public static string Probe(string bindAddress, int port)
    {
        if (port == 0) return "已关闭";
        if (!LocalEndpoint.IsPort(port)) return "无效";
        if (!IPAddress.TryParse(bindAddress, out var address)) return "地址无效";
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(address, port));
            return "可用";
        }
        catch (SocketException ex)
        {
            return ex.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => "占用",
                SocketError.AccessDenied => "受限",
                _ => "不可用"
            };
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true,
        CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryImagePath(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);

    private static bool MatchesImage(Process process, string expected)
    {
        // MainModule requires memory access to an elevated game. Only request its executable name.
        const uint queryLimitedInformation = 0x1000;
        using var handle = OpenProcess(queryLimitedInformation, false, process.Id);
        if (handle.IsInvalid) return false;
        var size = Math.Max(512, expected.Length + 1);
        var image = new StringBuilder(size);
        return QueryImagePath(handle, 0, image, ref size) &&
            string.Equals(image.ToString(), expected, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsGameRunning(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var gameFolder = Path.GetDirectoryName(path);
        if (gameFolder == null) return false;
        foreach (var expected in new[] { path, Path.Combine(gameFolder, "Game-Win64-Shipping.exe") })
        {
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(expected));
            try
            {
                foreach (var process in processes)
                    if (MatchesImage(process, expected)) return true;
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return false;
    }

    public void CheckClient(Preferences settings)
    {
        if (!File.Exists(settings.GamePath))
            throw new FileNotFoundException("未找到游戏程序，请核对配置中的 Loader.GamePath。");
        if (IsGameRunning(settings.GamePath))
            throw new InvalidOperationException("游戏已在运行，无需重复启动。");
    }

    public Process StartServer()
    {
        var executable = Path.Combine(Server, "MikuSB.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("未找到 Server\\MikuSB.exe。");
        // --launcher has its own IPC loop. Never redirect the interactive console implementation.
        return Process.Start(new ProcessStartInfo(executable, "--launcher")
        {
            WorkingDirectory = Server,
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Windows 未能启动本地服务端。");
    }

    public async Task<string> StartGameAsync(LocalEndpoint session, string args, CancellationToken token)
    {
        var reply = await LocalControl.SendAsync(Server, new(session.SessionId, "launch", args), token);
        if (!reply.Ok) throw new InvalidOperationException(reply.Text);
        return reply.Text;
    }

    public static void Reveal(string path)
    {
        var file = File.Exists(path);
        if (!file && !Directory.Exists(path)) throw new DirectoryNotFoundException("目录尚未建立，请先启动一次服务端。");
        using var browser = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            Arguments = file ? $"/select,\"{path}\"" : $"\"{path}\"", UseShellExecute = true
        });
    }
}
