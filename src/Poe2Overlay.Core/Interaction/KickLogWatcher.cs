using System.Text;
using System.Text.RegularExpressions;

namespace Poe2Overlay.Core.Interaction;

/// <summary>Watches the game's Client.txt for the "too many actions" kick. Only lines added after it starts count.</summary>
public sealed class KickLogWatcher
{
    // Anchored to the client's own prefix, so the same words typed in chat do not count.
    private static readonly Regex Kick = new(
        @"\[INFO Client \d+\] Abnormal disconnect: You have been kicked for performing too many actions too fast",
        RegexOptions.Compiled);

    private readonly string _path;
    private long _position;
    private string _partial = "";

    public KickLogWatcher(string path)
    {
        _path = path;
        _position = File.Exists(path) ? new FileInfo(path).Length : 0;
    }

    public bool Found => File.Exists(_path);
    public string FilePath => _path;
    /// <summary>Lines read since the watcher started. A running game keeps adding them.</summary>
    public long LinesRead { get; private set; }
    /// <summary>Why the last read failed, or null when it worked.</summary>
    public string? Error { get; private set; }

    /// <summary>True when a kick was logged since the last call.</summary>
    public bool Poll()
    {
        try
        {
            Error = null;
            if (!File.Exists(_path)) return false;
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < _position) (_position, _partial) = (0, ""); // the log was cleared
            if (stream.Length == _position) return false;
            stream.Position = _position;
            var bytes = new byte[Math.Min(stream.Length - _position, 1 << 20)];
            var read = stream.Read(bytes, 0, bytes.Length);
            _position += read;
            var lines = (_partial + Encoding.UTF8.GetString(bytes, 0, read)).Split('\n');
            _partial = lines[^1];
            LinesRead += lines.Length - 1;
            return lines[..^1].Any(Kick.IsMatch);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
