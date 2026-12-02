using System.IO;

namespace BPMusic;

internal sealed record AudioImportResult(List<string> Tracks, List<string> Errors);

internal static class AudioImporter
{
    private static readonly string[] PlayableExtensions = { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma" };

    public static string FileFilter => "音频文件|" + string.Join(";", PlayableExtensions.Select(extension => "*" + extension));

    public static bool IsPlayablePath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && PlayableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static AudioImportResult Import(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var result = new AudioImportResult(new(), new());
        foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsPlayablePath(path))
                result.Errors.Add($"「{Path.GetFileName(path)}」不支持此文件格式。");
            else if (!File.Exists(path))
                result.Errors.Add($"「{Path.GetFileName(path)}」找不到文件。");
            else
                result.Tracks.Add(path);
        }
        return result;
    }
}
