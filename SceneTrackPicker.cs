using System.IO;

namespace BPMusic;

internal sealed class SceneTrackPicker
{
    private readonly Dictionary<GameStage, string> _lastByStage = new();
    private string? _previous;

    internal void Reset()
    {
        _lastByStage.Clear();
        _previous = null;
    }

    internal int Pick(IReadOnlyList<string> tracks, GameStage stage, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var available = Enumerable.Range(0, tracks.Count).Where(i => exists(tracks[i])).ToList();
        if (available.Count == 0)
            return -1;

        ExcludeIfPossible(_previous);
        if (_lastByStage.TryGetValue(stage, out var previousInStage))
            ExcludeIfPossible(previousInStage);

        int index = available[Random.Shared.Next(available.Count)];
        _lastByStage[stage] = _previous = tracks[index];
        return index;

        void ExcludeIfPossible(string? previous)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            if (previous != null && available.Any(i => !comparer.Equals(tracks[i], previous)))
                available.RemoveAll(i => comparer.Equals(tracks[i], previous));
        }
    }
}
