using Xunit;

namespace BPMusic.Tests;

public sealed class PlaylistPlayerTests
{
    [Fact]
    public void ReturningToLobbyPicksADifferentOpeningTrack()
    {
        var picker = new SceneTrackPicker();
        string[] lobby = ["one.mp3", "two.mp3"];
        int first = picker.Pick(lobby, GameStage.Lobby, _ => true);
        picker.Pick(["pick.mp3"], GameStage.Pick, _ => true);
        Assert.NotEqual(first, picker.Pick(lobby, GameStage.Lobby, _ => true));
    }

    [Fact]
    public void OverlappingPlaylistsAvoidThePreviousOpeningTrack()
    {
        var picker = new SceneTrackPicker();
        picker.Pick(["one.mp3"], GameStage.Lobby, _ => true);
        Assert.Equal(1, picker.Pick(["ONE.mp3", "two.mp3"], GameStage.Pick, _ => true));
    }

    [Fact]
    public void OnlyAvailableTrackCanRepeat()
    {
        var picker = new SceneTrackPicker();
        string[] tracks = ["missing.mp3", "available.mp3"];
        for (int attempt = 0; attempt < 2; attempt++)
            Assert.Equal(1, picker.Pick(tracks, GameStage.Lobby, path => path == "available.mp3"));
    }

    [Fact]
    public void EmptyAndUnavailablePlaylistsPreserveHistory()
    {
        var picker = new SceneTrackPicker();
        picker.Pick(["one.mp3"], GameStage.Lobby, _ => true);
        Assert.Equal(-1, picker.Pick([], GameStage.Lobby, _ => true));
        Assert.Equal(-1, picker.Pick(["two.mp3"], GameStage.Lobby, _ => false));
        Assert.Equal(1, picker.Pick(["one.mp3", "two.mp3"], GameStage.Lobby, _ => true));
    }
}
