using System.IO;
using System.Text.Json.Serialization;

namespace BPMusic;

internal sealed class PlayerSettings
{
    // Packaged launchers can redirect AppData for child processes. The profile path is shared.
    internal static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".bp-music");

    private static readonly string LegacyDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BPMusic");

    private static readonly string PreferencesFile = Path.Combine(DataDirectory, "preferences.json");

    public double Volume { get; set; } = 0.45;
    public bool AutoPlay { get; set; } = true;
    public PlayerTheme Theme { get; set; }
    public GameStage? SelectedPlaylist { get; set; }

    // Read the old combined settings format during migration only.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<GameStage, List<string>>? Playlists { get; set; }

    internal static (PlayerSettings Settings, PlaylistLibrary Library) Load()
    {
        var legacyFile = Path.Combine(LegacyDirectory, "settings.json");
        var legacyBackup = Path.Combine(LegacyDirectory, "settings.backup.json");
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        var library = PlaylistLibrary.Open(DataDirectory, legacyFile, legacyBackup, packages);
        var settings = JsonStorage.Read<PlayerSettings>(PreferencesFile, out _)
            ?? JsonStorage.Read<PlayerSettings>(legacyFile, out _)
            ?? JsonStorage.Read<PlayerSettings>(legacyBackup, out _)
            ?? new PlayerSettings();

        settings.Volume = Math.Clamp(settings.Volume, 0, 1);
        if (settings.SelectedPlaylist == GameStage.Queue)
            settings.SelectedPlaylist = GameStage.Lobby;
        settings.Playlists = null;
        return (settings, library);
    }

    public void Save() => JsonStorage.Write(PreferencesFile, this);
}
