using System.IO;

namespace BPMusic;

internal sealed class PlaylistLibrary
{
    private readonly string _file;
    private readonly string _backup;
    private Dictionary<GameStage, List<string>> _playlists;
    private bool _primaryReadable;

    private PlaylistLibrary(string file, string backup, Dictionary<GameStage, List<string>> playlists)
    {
        _file = file;
        _backup = backup;
        _playlists = playlists;
    }

    internal bool CanEdit { get; private set; } = true;
    internal string? StartupMessage { get; private set; }
    internal bool HasTracks => _playlists.Values.Any(tracks => tracks.Count > 0);
    internal IReadOnlyList<string> Tracks(GameStage stage) => _playlists[stage];

    internal static PlaylistLibrary Open(string directory, string legacyFile, string legacyBackup, string packagesDirectory)
    {
        var file = Path.Combine(directory, "playlists.json");
        var backup = Path.Combine(directory, "playlists.backup.json");
        var primary = JsonStorage.Read<Dictionary<GameStage, List<string>>>(file, out var failed, IsComplete);
        if (primary is not null)
            return new PlaylistLibrary(file, backup, Normalize(primary)) { _primaryReadable = true };

        var savedBackup = JsonStorage.Read<Dictionary<GameStage, List<string>>>(backup, out var backupFailed, IsComplete);
        if (savedBackup is not null)
        {
            var restored = new PlaylistLibrary(file, backup, Normalize(savedBackup));
            restored.Initialize("已从备份恢复歌单。", writeBackup: false);
            return restored;
        }

        if (failed || backupFailed)
            return Unreadable(file, backup, file);

        var legacy = JsonStorage.Read<PlayerSettings>(legacyFile, out failed, settings => settings.Playlists is not null)
            ?? JsonStorage.Read<PlayerSettings>(legacyBackup, out backupFailed, settings => settings.Playlists is not null);
        if (legacy is null && (failed || backupFailed))
            return Unreadable(file, backup, legacyFile);

        var playlists = Normalize(legacy?.Playlists);
        // An MSIX launcher can give v0.1.0 a private view of LocalAppData.
        // Inspect only BP Music settings, and only on first migration.
        if (Directory.Exists(packagesDirectory))
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var package in Directory.EnumerateDirectories(packagesDirectory, "*", options).Order(StringComparer.OrdinalIgnoreCase))
            {
                var oldDirectory = Path.Combine(package, "LocalCache", "Local", "BPMusic");
                var oldFile = Path.Combine(oldDirectory, "settings.json");
                var oldBackup = Path.Combine(oldDirectory, "settings.backup.json");
                if (!File.Exists(oldFile) && !File.Exists(oldBackup))
                    continue;

                var old = JsonStorage.Read<PlayerSettings>(oldFile, out _, settings => settings.Playlists is not null)
                    ?? JsonStorage.Read<PlayerSettings>(oldBackup, out _, settings => settings.Playlists is not null);
                if (old?.Playlists is null)
                    continue;

                foreach (var (stage, paths) in Normalize(old.Playlists))
                    playlists[stage] = playlists[stage].Union(paths, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
        var library = new PlaylistLibrary(file, backup, playlists);
        library.Initialize(legacy is null ? null : "旧歌单已迁入独立文件。", writeBackup: true);
        return library;
    }

    private static PlaylistLibrary Unreadable(string file, string backup, string unreadablePath) =>
        new(file, backup, Normalize(null))
        {
            CanEdit = false,
            StartupMessage = $"无法读取歌单。请检查 {unreadablePath}，然后重新打开播放器。"
        };

    private static bool IsComplete(Dictionary<GameStage, List<string>> playlists) =>
        GameStages.Playlists.All(option => playlists.TryGetValue(option.Stage, out var tracks) && tracks is not null);

    private static Dictionary<GameStage, List<string>> Normalize(Dictionary<GameStage, List<string>>? source)
    {
        var playlists = GameStages.Playlists.ToDictionary(option => option.Stage, _ => new List<string>());
        if (source is null)
            return playlists;

        foreach (var option in GameStages.Playlists)
        {
            source.TryGetValue(option.Stage, out var tracks);
            IEnumerable<string> paths = tracks ?? Enumerable.Empty<string>();
            if (option.Stage == GameStage.Lobby && source.TryGetValue(GameStage.Queue, out var queue) && queue is not null)
                paths = paths.Concat(queue);

            // Keep paths for drives that are unplugged or temporarily unavailable.
            playlists[option.Stage] = paths.Where(AudioImporter.IsPlayablePath)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        return playlists;
    }

    private void Initialize(string? message, bool writeBackup)
    {
        try
        {
            if (writeBackup)
                JsonStorage.Write(_backup, _playlists);
            JsonStorage.Write(_file, _playlists);
            _primaryReadable = true;
            StartupMessage = message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StartupMessage = $"无法写入歌单文件 {_file}。";
        }
    }

    internal bool TrySave(GameStage stage, List<string> tracks, out string? error)
    {
        if (!CanEdit)
        {
            error = StartupMessage;
            return false;
        }

        var updated = new Dictionary<GameStage, List<string>>(_playlists) { [stage] = tracks };
        try
        {
            JsonStorage.Write(_file, updated, _primaryReadable ? _backup : null);
            _primaryReadable = true;
            _playlists = updated;
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = $"歌单保存失败，请检查 {_file} 后重试。";
            return false;
        }
    }
}
