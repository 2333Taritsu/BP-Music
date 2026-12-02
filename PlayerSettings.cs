using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BPMusic;

internal sealed class PlayerSettings
{
    internal static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BPMusic");

    private static readonly string FileName = Path.Combine(DataDirectory, "settings.json");
    private static readonly string BackupName = Path.Combine(DataDirectory, "settings.backup.json");
    private bool _primaryReadable;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public double Volume { get; set; } = 0.45;
    public bool AutoPlay { get; set; } = true;
    public PlayerTheme Theme { get; set; }
    public GameStage? SelectedPlaylist { get; set; }
    public Dictionary<GameStage, List<string>> Playlists { get; set; } = new();
    internal bool NeedsPlaylistMigrationSave { get; private set; }

    public static PlayerSettings Load(out string? error)
    {
        if (TryLoad(FileName, out var settings, out bool primaryFailed))
        {
            settings!._primaryReadable = true;
            error = null;
            return settings;
        }
        if (TryLoad(BackupName, out settings, out bool backupFailed))
        {
            error = "已读取上一次保存的歌单备份。";
            return settings!;
        }
        error = primaryFailed || backupFailed ? "读取歌单设置失败，原文件已保留。" : null;
        return new PlayerSettings();
    }

    private static bool TryLoad(string path, out PlayerSettings? settings, out bool failed)
    {
        settings = null;
        failed = false;
        try
        {
            settings = JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(path), JsonOptions)
                ?? throw new JsonException("Missing player settings.");
            settings.Volume = Math.Clamp(settings.Volume, 0, 1);
            settings.Playlists ??= new();
            settings.MergeLegacyQueue();
            foreach (var playlist in GameStages.Playlists)
            {
                if (settings.Playlists.TryGetValue(playlist.Stage, out var tracks))
                    settings.Playlists[playlist.Stage] = (tracks ?? new List<string>())
                        .Where(AudioImporter.IsPlayablePath)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
            }
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            failed = true;
            return false;
        }
    }

    private void MergeLegacyQueue()
    {
        if (Playlists.Remove(GameStage.Queue, out var queue))
        {
            if (queue is { Count: > 0 })
            {
                Playlists.TryGetValue(GameStage.Lobby, out var lobby);
                Playlists[GameStage.Lobby] = (lobby ?? new List<string>()).Concat(queue).ToList();
            }
            NeedsPlaylistMigrationSave = true;
        }

        if (SelectedPlaylist == GameStage.Queue)
        {
            SelectedPlaylist = GameStage.Lobby;
            NeedsPlaylistMigrationSave = true;
        }
    }

    public List<string> Tracks(GameStage stage)
    {
        if (!Playlists.TryGetValue(stage, out var tracks))
        {
            tracks = new List<string>();
            Playlists.Add(stage, tracks);
        }
        return tracks;
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        var temporary = Path.Combine(DataDirectory, $"settings-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, this, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(FileName))
            {
                var backup = _primaryReadable
                    ? BackupName
                    : Path.Combine(DataDirectory, $"settings.unreadable-{Guid.NewGuid():N}.json");
                File.Replace(temporary, FileName, backup);
            }
            else
            {
                File.Move(temporary, FileName);
            }
            _primaryReadable = true;
            NeedsPlaylistMigrationSave = false;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
