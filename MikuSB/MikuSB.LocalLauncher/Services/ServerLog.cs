using System.IO;
using System.Text;

namespace MikuSB.LocalLauncher.Services;

internal sealed class ServerLog
{
    private static readonly string[] PrivateFields = ["?", "body=", "token=", "password=", "Authorization:", "Cookie:"];
    private const int Limit = 48 * 1024;
    private (string Path, long Created, long Updated, long Length) _stamp;
    private long _clearedAt;
    private string _text = "";

    public void Clear()
    {
        _clearedAt = _stamp.Length;
        _text = "";
    }

    public string Read(string directory)
    {
        var info = new FileInfo(Path.Combine(directory, "Server.log"));
        if (!info.Exists) return "尚未生成运行日志。";
        var stamp = (info.FullName, info.CreationTimeUtc.Ticks, info.LastWriteTimeUtc.Ticks, info.Length);
        if (_stamp == stamp) return _text;
        if (_stamp.Path != info.FullName || _stamp.Created != info.CreationTimeUtc.Ticks || info.Length < _stamp.Length)
            _clearedAt = 0;
        using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(_clearedAt, info.Length - Limit);
        stream.Position = start;
        var bytes = new byte[(int)(info.Length - start)];
        var count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        var lines = Encoding.UTF8.GetString(bytes, 0, count).Split('\n');
        var recent = lines.Skip(start > _clearedAt ? 1 : 0).TakeLast(280).Select(Summary);
        _text = string.Join('\n', recent).TrimEnd();
        _stamp = stamp;
        return _text;
    }

    private static string Summary(string line)
    {
        var text = line.TrimEnd('\r');
        foreach (var marker in PrivateFields)
        {
            var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index >= 0) text = text[..index] + "…";
        }
        return text.Length > 900 ? text[..900] + "…" : text;
    }
}
