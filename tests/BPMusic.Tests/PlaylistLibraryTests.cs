using System.Text.Json;
using Xunit;

namespace BPMusic.Tests;

public sealed class PlaylistLibraryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bp-music-tests", Guid.NewGuid().ToString("N"));
    private string DataDirectory => Path.Combine(_directory, "data");
    private string LegacyFile => Path.Combine(_directory, "legacy", "settings.json");
    private string LegacyBackup => Path.Combine(_directory, "legacy", "settings.backup.json");
    private string PackagesDirectory => Path.Combine(_directory, "packages");

    [Fact]
    public void SavesTracksAndLoadsThemAfterReopening()
    {
        var library = Open();
        var tracks = new List<string> { TrackPath("first.mp3"), TrackPath("second.flac") };

        Assert.True(library.TrySave(GameStage.Lobby, tracks, out var error), error);

        var reopened = Open();

        Assert.Equal(tracks, reopened.Tracks(GameStage.Lobby));
        Assert.True(reopened.HasTracks);
    }

    [Fact]
    public void WritesBackupAndRestoresItWhenPrimaryFileIsCorrupt()
    {
        var library = Open();
        var original = new List<string> { TrackPath("original.mp3") };
        var later = new List<string> { TrackPath("later.mp3") };
        Assert.True(library.TrySave(GameStage.Lobby, original, out var firstError), firstError);
        Assert.True(library.TrySave(GameStage.Lobby, later, out var secondError), secondError);

        File.WriteAllText(Path.Combine(DataDirectory, "playlists.json"), "{");
        var reopened = Open();

        Assert.Equal(original, reopened.Tracks(GameStage.Lobby));
        Assert.Contains("备份", reopened.StartupMessage);
        Assert.Equal(original, Open().Tracks(GameStage.Lobby));
    }

    [Fact]
    public void MigratesLegacyPlaylistsAndCombinesQueueIntoLobby()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyFile)!);
        var legacy = new PlayerSettings
        {
            Playlists = new Dictionary<GameStage, List<string>>
            {
                [GameStage.Lobby] = new() { TrackPath("lobby.mp3") },
                [GameStage.Queue] = new() { TrackPath("queue.mp3"), TrackPath("lobby.mp3") },
                [GameStage.Pick] = new() { TrackPath("pick.flac") }
            }
        };
        JsonStorage.Write(LegacyFile, legacy);

        var library = Open();

        Assert.Equal(new[] { TrackPath("lobby.mp3"), TrackPath("queue.mp3") }, library.Tracks(GameStage.Lobby));
        Assert.Equal(new[] { TrackPath("pick.flac") }, library.Tracks(GameStage.Pick));
        Assert.True(File.Exists(Path.Combine(DataDirectory, "playlists.json")));
        Assert.Equal(library.Tracks(GameStage.Lobby), Open().Tracks(GameStage.Lobby));
    }

    [Fact]
    public void MigratesExistingStandalonePlaylistFileIntoDefaultSet()
    {
        var oldPlaylists = GameStages.Playlists.ToDictionary(
            option => option.Stage,
            option => option.Stage == GameStage.Pick
                ? new List<string> { TrackPath("old-pick.mp3") }
                : new List<string>());
        Directory.CreateDirectory(DataDirectory);
        JsonStorage.Write(Path.Combine(DataDirectory, "playlists.json"), oldPlaylists);

        var library = Open();

        Assert.Equal("默认播放集", library.ActiveSetName);
        Assert.Single(library.Sets);
        Assert.Equal(new[] { TrackPath("old-pick.mp3") }, library.Tracks(GameStage.Pick));
        Assert.Equal(library.Tracks(GameStage.Pick), Open().Tracks(GameStage.Pick));
    }

    [Fact]
    public void RetainsPathsForUnavailableAudioFiles()
    {
        var missingTrack = TrackPath("unplugged-drive.mp3");
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(Path.Combine(DataDirectory, "playlists.json"), JsonSerializer.Serialize(
            GameStages.Playlists.ToDictionary(
                option => option.Stage,
                option => option.Stage == GameStage.Lobby ? new List<string> { missingTrack } : new List<string>()),
            new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));

        var library = Open();

        Assert.Equal(new[] { missingTrack }, library.Tracks(GameStage.Lobby));
    }

    [Fact]
    public void KeepsStagePlaylistsIndependentAcrossPlaybackSetsAndRestoresActiveSet()
    {
        var library = Open();
        var defaultTrack = TrackPath("default.mp3");
        Assert.True(library.TrySave(GameStage.Lobby, new() { defaultTrack }, out var saveError), saveError);

        Assert.True(library.TryCreateSet("夜间", out var createError), createError);
        string nightSetId = library.ActiveSetId;
        Assert.Empty(library.Tracks(GameStage.Lobby));
        var nightTrack = TrackPath("night.mp3");
        Assert.True(library.TrySave(GameStage.Lobby, new() { nightTrack }, out saveError), saveError);
        Assert.True(library.TrySelectSet(library.Sets[0].Id, out var selectError), selectError);

        Assert.Equal(new[] { defaultTrack }, library.Tracks(GameStage.Lobby));
        Assert.True(library.TrySelectSet(nightSetId, out selectError), selectError);
        var reopened = Open();

        Assert.Equal(nightSetId, reopened.ActiveSetId);
        Assert.Equal("夜间", reopened.ActiveSetName);
        Assert.Equal(new[] { nightTrack }, reopened.Tracks(GameStage.Lobby));
        Assert.Equal(2, reopened.Sets.Count);
    }

    [Fact]
    public void CanRenameAndDeletePlaybackSetsWhileKeepingOneSet()
    {
        var library = Open();
        Assert.True(library.TryCreateSet("临时", out var error), error);
        Assert.True(library.TryRenameActiveSet("赛事", out error), error);
        Assert.Equal("赛事", library.ActiveSetName);
        Assert.True(library.TryDeleteActiveSet(out error), error);
        Assert.Single(library.Sets);
        Assert.False(library.TryDeleteActiveSet(out error));
        Assert.Contains("至少", error);
    }

    private PlaylistLibrary Open() => PlaylistLibrary.Open(DataDirectory, LegacyFile, LegacyBackup, PackagesDirectory);

    private string TrackPath(string fileName) => Path.Combine(_directory, "music", fileName);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

}
