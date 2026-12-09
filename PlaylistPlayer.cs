using System.IO;
using System.Windows.Media;

namespace BPMusic;

internal sealed class PlaylistPlayer : IDisposable
{
    private MediaPlayer? _player;
    private IReadOnlyList<string> _tracks = Array.Empty<string>();
    private int _index;
    private int _failedTracks;
    private double _volume;
    private readonly SceneTrackPicker _picker = new();

    public event Action? Changed;
    public string? CurrentTrack => _player is null ? null : _tracks[_index];
    public string? Error { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Position => _player?.Position ?? TimeSpan.Zero;
    public TimeSpan Duration => _player?.NaturalDuration is { HasTimeSpan: true } duration
        ? duration.TimeSpan
        : TimeSpan.Zero;

    public void SetVolume(double volume)
    {
        _volume = volume;
        if (_player is not null)
            _player.Volume = volume;
    }

    public void Start(IReadOnlyList<string> tracks, int index = 0)
    {
        _tracks = tracks.ToArray();
        _failedTracks = 0;
        Error = null;
        if (_tracks.Count == 0)
        {
            Stop();
            return;
        }
        _index = index;
        OpenCurrent();
    }

    public void StartRandom(IReadOnlyList<string> tracks, GameStage stage)
    {
        int index = _picker.Pick(tracks, stage);
        if (index < 0)
        {
            // Let the player report missing files when the list contains stale paths.
            Start(tracks);
            return;
        }
        Start(tracks, index);
    }

    public void ResetRandomHistory() => _picker.Reset();

    public void Step(int direction)
    {
        if (_tracks.Count == 0)
            return;
        _failedTracks = 0;
        Error = null;
        _index = (_index + direction + _tracks.Count) % _tracks.Count;
        OpenCurrent();
    }

    public void UpdateTracks(IReadOnlyList<string> tracks, GameStage? randomStage = null)
    {
        if (CurrentTrack is { } current)
        {
            var updated = tracks.ToList();
            int index = updated.IndexOf(current);
            if (index >= 0)
            {
                _tracks = updated;
                _index = index;
                return;
            }
        }
        if (randomStage is { } stage)
            StartRandom(tracks, stage);
        else
            Start(tracks);
    }

    public void Toggle()
    {
        if (_player is null)
            return;
        if (IsPlaying)
            _player.Pause();
        else
            _player.Play();
        IsPlaying = !IsPlaying;
        Changed?.Invoke();
    }

    public void Stop()
    {
        ReleasePlayer();
        _tracks = Array.Empty<string>();
        Error = null;
        Changed?.Invoke();
    }

    private void OpenCurrent()
    {
        ReleasePlayer();
        while (_failedTracks < _tracks.Count && !File.Exists(_tracks[_index]))
        {
            Error = $"找不到「{Path.GetFileName(_tracks[_index])}」";
            AdvanceAfterFailure();
        }

        if (_failedTracks < _tracks.Count)
        {
            var player = new MediaPlayer { Volume = _volume };
            _player = player;
            player.MediaOpened += (_, _) =>
            {
                if (_player != player)
                    return;
                _failedTracks = 0;
                Error = null;
                Changed?.Invoke();
            };
            player.MediaEnded += (_, _) =>
            {
                if (_player == player)
                    Step(1);
            };
            player.MediaFailed += (_, _) =>
            {
                if (_player != player)
                    return;
                Error = $"无法播放「{Path.GetFileName(_tracks[_index])}」";
                AdvanceAfterFailure();
                OpenCurrent();
            };
            try
            {
                player.Open(new Uri(_tracks[_index], UriKind.Absolute));
                player.Play();
                IsPlaying = true;
            }
            catch (Exception exception) when (exception is UriFormatException or InvalidOperationException)
            {
                Error = $"无法打开「{Path.GetFileName(_tracks[_index])}」";
                AdvanceAfterFailure();
                OpenCurrent();
                return;
            }
        }
        Changed?.Invoke();
    }

    private void AdvanceAfterFailure()
    {
        _failedTracks++;
        _index = (_index + 1) % _tracks.Count;
    }

    private void ReleasePlayer()
    {
        var old = _player;
        _player = null;
        IsPlaying = false;
        old?.Close();
    }

    public void Dispose() => ReleasePlayer();
}
