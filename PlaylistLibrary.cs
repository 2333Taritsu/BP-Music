using System.IO;

namespace BPMusic;

internal sealed class PlaylistSetData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "默认播放集";
    public Dictionary<GameStage, List<string>> Playlists { get; set; } = new();
}

internal sealed class PlaylistStoreData
{
    public string ActiveSetId { get; set; } = string.Empty;
    public List<PlaylistSetData> Sets { get; set; } = new();
}

internal sealed class PlaylistLibrary
{
    private readonly string _file;
    private readonly string _backup;
    private PlaylistStoreData _store;
    private bool _primaryReadable;

    private PlaylistLibrary(string file, string backup, PlaylistStoreData store)
    {
        _file = file;
        _backup = backup;
        _store = store;
    }

    private PlaylistSetData ActiveSet => _store.Sets.First(set => set.Id == _store.ActiveSetId);

    internal bool CanEdit { get; private set; } = true;
    internal string? StartupMessage { get; private set; }
    internal string ActiveSetId => ActiveSet.Id;
    internal string ActiveSetName => ActiveSet.Name;
    internal IReadOnlyList<PlaylistSetData> Sets => _store.Sets;
    internal bool HasTracks => ActiveSet.Playlists.Values.Any(tracks => tracks.Count > 0);
    internal IReadOnlyList<string> Tracks(GameStage stage) => ActiveSet.Playlists[stage];

    internal static PlaylistLibrary Open(string directory, string legacyFile, string legacyBackup, string packagesDirectory)
    {
        var file = Path.Combine(directory, "playlists.json");
        var backup = Path.Combine(directory, "playlists.backup.json");
        var primary = JsonStorage.Read<PlaylistStoreData>(file, out var failed);
        if (primary?.Sets is { Count: > 0 })
        {
            if (!IsComplete(primary))
                failed = true;
            else
                return new PlaylistLibrary(file, backup, NormalizeStore(primary)) { _primaryReadable = true };
        }

        var oldPrimary = JsonStorage.Read<Dictionary<GameStage, List<string>>>(file, out failed, IsLegacyComplete);
        if (oldPrimary is not null)
            return Migrate(file, backup, CreateDefaultStore(oldPrimary), "歌单数据已升级为播放集格式。");

        var savedBackup = JsonStorage.Read<PlaylistStoreData>(backup, out var backupFailed);
        if (savedBackup?.Sets is { Count: > 0 })
        {
            if (!IsComplete(savedBackup))
                backupFailed = true;
            else
            {
                var restored = new PlaylistLibrary(file, backup, NormalizeStore(savedBackup));
                restored.Initialize("已从备份恢复歌单。", writeBackup: false);
                return restored;
            }
        }

        var oldBackup = JsonStorage.Read<Dictionary<GameStage, List<string>>>(backup, out backupFailed, IsLegacyComplete);
        if (oldBackup is not null)
            return Migrate(file, backup, CreateDefaultStore(oldBackup), "已从备份恢复并升级歌单数据。");

        if (failed || backupFailed)
            return Unreadable(file, backup, file);

        var legacy = JsonStorage.Read<PlayerSettings>(legacyFile, out failed, settings => settings.Playlists is not null)
            ?? JsonStorage.Read<PlayerSettings>(legacyBackup, out backupFailed, settings => settings.Playlists is not null);
        if (legacy is null && (failed || backupFailed))
            return Unreadable(file, backup, legacyFile);

        var playlists = Normalize(legacy?.Playlists);
        if (Directory.Exists(packagesDirectory))
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var package in Directory.EnumerateDirectories(packagesDirectory, "*", options).Order(StringComparer.OrdinalIgnoreCase))
            {
                var oldDirectory = Path.Combine(package, "LocalCache", "Local", "BPMusic");
                var oldFile = Path.Combine(oldDirectory, "settings.json");
                var oldPackageBackup = Path.Combine(oldDirectory, "settings.backup.json");
                if (!File.Exists(oldFile) && !File.Exists(oldPackageBackup))
                    continue;

                var old = JsonStorage.Read<PlayerSettings>(oldFile, out _, settings => settings.Playlists is not null)
                    ?? JsonStorage.Read<PlayerSettings>(oldPackageBackup, out _, settings => settings.Playlists is not null);
                if (old?.Playlists is null)
                    continue;

                foreach (var (stage, paths) in Normalize(old.Playlists))
                    playlists[stage] = playlists[stage].Union(paths, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
        return Migrate(file, backup, CreateDefaultStore(playlists), legacy is null ? null : "旧歌单已迁入独立文件。");
    }

    private static PlaylistLibrary Migrate(string file, string backup, PlaylistStoreData store, string? message)
    {
        var library = new PlaylistLibrary(file, backup, store);
        library.Initialize(message, writeBackup: true);
        return library;
    }

    private static PlaylistLibrary Unreadable(string file, string backup, string unreadablePath) =>
        new(file, backup, CreateDefaultStore(null))
        {
            CanEdit = false,
            StartupMessage = $"无法读取歌单。请检查 {unreadablePath}，然后重新打开播放器。"
        };

    private static bool IsComplete(PlaylistStoreData store) =>
        store.Sets is { Count: > 0 }
        && store.Sets.All(set => set is not null
            && !string.IsNullOrWhiteSpace(set.Id)
            && !string.IsNullOrWhiteSpace(set.Name)
            && set.Playlists is not null
            && IsLegacyComplete(set.Playlists))
        && store.Sets.Select(set => set.Id).Distinct(StringComparer.Ordinal).Count() == store.Sets.Count
        && store.Sets.Any(set => set.Id == store.ActiveSetId);

    private static bool IsLegacyComplete(Dictionary<GameStage, List<string>> playlists) =>
        GameStages.Playlists.All(option => playlists.TryGetValue(option.Stage, out var tracks) && tracks is not null);

    private static PlaylistStoreData NormalizeStore(PlaylistStoreData source)
    {
        var sets = source.Sets.Select(set => new PlaylistSetData
        {
            Id = set.Id,
            Name = set.Name.Trim(),
            Playlists = Normalize(set.Playlists)
        }).ToList();
        string activeSetId = sets.Any(set => set.Id == source.ActiveSetId) ? source.ActiveSetId : sets[0].Id;
        return new PlaylistStoreData { ActiveSetId = activeSetId, Sets = sets };
    }

    private static PlaylistStoreData CreateDefaultStore(Dictionary<GameStage, List<string>>? playlists)
    {
        var set = new PlaylistSetData { Name = "默认播放集", Playlists = Normalize(playlists) };
        return new PlaylistStoreData { ActiveSetId = set.Id, Sets = new List<PlaylistSetData> { set } };
    }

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
                JsonStorage.Write(_backup, _store);
            JsonStorage.Write(_file, _store);
            _primaryReadable = true;
            StartupMessage = message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StartupMessage = $"无法写入歌单文件 {_file}。";
        }
    }

    private bool TrySave(PlaylistStoreData updated, out string? error)
    {
        if (!CanEdit)
        {
            error = StartupMessage;
            return false;
        }

        try
        {
            JsonStorage.Write(_file, updated, _primaryReadable ? _backup : null);
            _primaryReadable = true;
            _store = updated;
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = $"歌单保存失败，请检查 {_file} 后重试。";
            return false;
        }
    }

    internal bool TrySave(GameStage stage, List<string> tracks, out string? error)
    {
        var updated = CloneStore();
        updated.Sets.First(set => set.Id == updated.ActiveSetId).Playlists[stage] = tracks.ToList();
        return TrySave(updated, out error);
    }

    internal bool TryCreateSet(string name, out string? error)
    {
        string normalizedName = name.Trim();
        if (normalizedName.Length == 0)
        {
            error = "播放集名称不能为空。";
            return false;
        }
        if (_store.Sets.Any(set => string.Equals(set.Name, normalizedName, StringComparison.OrdinalIgnoreCase)))
        {
            error = "已有同名播放集。";
            return false;
        }

        var updated = CloneStore();
        var set = new PlaylistSetData { Name = normalizedName, Playlists = Normalize(null) };
        updated.Sets.Add(set);
        updated.ActiveSetId = set.Id;
        return TrySave(updated, out error);
    }

    internal bool TryRenameActiveSet(string name, out string? error)
    {
        string normalizedName = name.Trim();
        if (normalizedName.Length == 0)
        {
            error = "播放集名称不能为空。";
            return false;
        }
        if (_store.Sets.Any(set => set.Id != ActiveSetId
            && string.Equals(set.Name, normalizedName, StringComparison.OrdinalIgnoreCase)))
        {
            error = "已有同名播放集。";
            return false;
        }

        var updated = CloneStore();
        updated.Sets.First(set => set.Id == updated.ActiveSetId).Name = normalizedName;
        return TrySave(updated, out error);
    }

    internal bool TryDeleteActiveSet(out string? error)
    {
        if (_store.Sets.Count < 2)
        {
            error = "至少需要保留一个播放集。";
            return false;
        }
        var updated = CloneStore();
        int index = updated.Sets.FindIndex(set => set.Id == updated.ActiveSetId);
        updated.Sets.RemoveAt(index);
        updated.ActiveSetId = updated.Sets[Math.Min(index, updated.Sets.Count - 1)].Id;
        return TrySave(updated, out error);
    }

    internal bool TrySelectSet(string id, out string? error)
    {
        if (!_store.Sets.Any(set => set.Id == id))
        {
            error = "找不到所选播放集。";
            return false;
        }
        var updated = CloneStore();
        updated.ActiveSetId = id;
        return TrySave(updated, out error);
    }

    private PlaylistStoreData CloneStore() => new()
    {
        ActiveSetId = _store.ActiveSetId,
        Sets = _store.Sets.Select(set => new PlaylistSetData
        {
            Id = set.Id,
            Name = set.Name,
            Playlists = set.Playlists.ToDictionary(pair => pair.Key, pair => pair.Value.ToList())
        }).ToList()
    };
}
