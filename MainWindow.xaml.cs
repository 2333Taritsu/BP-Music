using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BPMusic;

public partial class MainWindow : Window
{
    private sealed class PlaylistRow : INotifyPropertyChanged
    {
        private int _trackCount;

        public PlaylistRow(StageOption option, int trackCount)
        {
            Stage = option.Stage;
            Label = option.Label;
            _trackCount = trackCount;
        }

        public GameStage Stage { get; }
        public string Label { get; }

        public int TrackCount
        {
            get => _trackCount;
            set
            {
                _trackCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TrackCount)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed record TrackRow(string Path, bool IsMissing)
    {
        public string Title => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string Format => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
    }

    private readonly CancellationTokenSource _shutdown = new();
    private readonly PlaylistPlayer _player = new();
    private readonly PlayerSettings _settings;
    private readonly PlaylistLibrary _library;
    private readonly PlaylistRow[] _playlists;
    private readonly DispatcherTimer _playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private static readonly Brush ConnectedBrush = Brushes.LightGreen;
    private static readonly Brush WaitingBrush = Brushes.SandyBrown;
    private Task? _monitor;
    private IReadOnlyDictionary<GameStage, string>? _demoMusic;
    private GameStage _liveStage;
    private GameStage _stage;
    private GameStage? _automaticSource;
    private GameStage? _previewSource;
    private string _connection = "等待英雄联盟客户端";
    private string? _settingsError;
    private string? _libraryError;
    private string? _notice;
    private bool _importing;
    private bool _ready;
    private bool _demo;
    private bool _closing;
    private bool _dirty;
    private bool _updatingSetSelector;

    internal MainWindow(PlayerSettings settings, PlaylistLibrary library)
    {
        _settings = settings;
        _library = library;
        _libraryError = library.StartupMessage;
        InitializeComponent();
        AddTracksButton.IsEnabled = _library.CanEdit;
        PlaybackSetCombo.IsEnabled = _library.CanEdit;
        CreateSetButton.IsEnabled = RenameSetButton.IsEnabled = DeleteSetButton.IsEnabled = _library.CanEdit;
        RefreshPlaybackSetSelector();
        PlayerThemes.Apply(Resources, _settings.Theme);
        var themeTab = _settings.Theme switch
        {
            PlayerTheme.Worlds => WorldsTheme,
            PlayerTheme.Msi => MsiTheme,
            PlayerTheme.FirstStand => FirstStandTheme,
            _ => ClientTheme
        };
        themeTab.IsChecked = true;
        AutoPlayCheck.IsChecked = _settings.AutoPlay;
        VolumeSlider.Value = _settings.Volume * 100;
        VolumeLabel.Text = $"{VolumeSlider.Value:0}%";
        _player.SetVolume(_settings.Volume);

        _playlists = GameStages.Playlists
            .Select(option => new PlaylistRow(option, _library.Tracks(option.Stage).Count))
            .ToArray();
        var lastPlaylist = _playlists.FirstOrDefault(row => row.Stage == _settings.SelectedPlaylist);
        PlaylistList.ItemsSource = _playlists;
        PlaylistList.SelectedItem = lastPlaylist is { TrackCount: > 0 }
            ? lastPlaylist
            : _playlists.FirstOrDefault(row => row.TrackCount > 0) ?? lastPlaylist ?? _playlists[0];
        DemoStages.ItemsSource = GameStages.Demo;
        DemoStages.SelectedIndex = 0;
        _player.Changed += RenderPlayback;
        _playbackTimer.Tick += (_, _) => RenderProgress();
        _saveTimer.Tick += (_, _) => SaveSettings();
        _ready = true;
        RenderPlaylist();
        RenderStage();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PlayerThemes.ApplyCaption(new WindowInteropHelper(this).Handle);
    }

    private void ThemeChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: PlayerTheme theme })
            return;

        _settings.Theme = theme;
        PlayerThemes.Apply(Resources, theme);
        ScheduleSave();
    }

    private void WindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_monitor is not null)
            return;
        _playbackTimer.Start();
        _monitor = MonitorAsync(_shutdown.Token);
    }

    private void WindowActivated(object? sender, EventArgs e)
    {
        if (!_ready)
            return;

        string? selectedPath = (TrackList.SelectedItem as TrackRow)?.Path;
        RenderPlaylist(selectedPath);
        RenderPlayback();
    }

    private void RefreshPlaybackSetSelector()
    {
        _updatingSetSelector = true;
        PlaybackSetCombo.ItemsSource = _library.Sets;
        PlaybackSetCombo.SelectedValue = _library.ActiveSetId;
        DeleteSetButton.IsEnabled = _library.CanEdit && _library.Sets.Count > 1;
        _updatingSetSelector = false;
    }

    private void PlaybackSetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updatingSetSelector || PlaybackSetCombo.SelectedValue is not string setId
            || setId == _library.ActiveSetId)
            return;

        if (!_library.TrySelectSet(setId, out _libraryError))
        {
            RefreshPlaybackSetSelector();
            RenderPlayback();
            return;
        }
        ActivatePlaybackSet();
    }

    private void ActivatePlaybackSet()
    {
        foreach (var row in _playlists)
            row.TrackCount = _library.Tracks(row.Stage).Count;

        _player.ResetRandomHistory();
        _previewSource = null;
        _automaticSource = null;
        RenderPlaylist((TrackList.SelectedItem as TrackRow)?.Path);

        if (_stage == GameStage.InGame)
            _player.Stop();
        else if (_demo || _settings.AutoPlay)
            StartAutomatic(force: true);
        else
            _player.Stop();

        _notice = $"已切换到「{_library.ActiveSetName}」。";
        RenderPlayback();
    }

    private string? PromptForSetName(string title, string initialName)
    {
        var input = new TextBox { Text = initialName, Margin = new Thickness(0, 0, 0, 14), MinWidth = 300 };
        var save = new Button { Content = "确定", IsDefault = true, MinWidth = 76, Margin = new Thickness(0, 0, 7, 0) };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 76 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(new TextBlock { Text = "播放集名称", Margin = new Thickness(0, 0, 0, 6) });
        content.Children.Add(input);
        content.Children.Add(buttons);
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = content
        };
        save.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return dialog.ShowDialog() == true ? input.Text : null;
    }

    private void CreatePlaybackSet(object sender, RoutedEventArgs e)
    {
        string? name = PromptForSetName("新建播放集", "新播放集");
        if (name is null)
            return;
        if (!_library.TryCreateSet(name, out _libraryError))
        {
            RenderPlayback();
            return;
        }
        RefreshPlaybackSetSelector();
        ActivatePlaybackSet();
    }

    private void RenamePlaybackSet(object sender, RoutedEventArgs e)
    {
        string? name = PromptForSetName("重命名播放集", _library.ActiveSetName);
        if (name is null)
            return;
        if (!_library.TryRenameActiveSet(name, out _libraryError))
        {
            RenderPlayback();
            return;
        }
        RefreshPlaybackSetSelector();
        _notice = $"播放集已重命名为「{_library.ActiveSetName}」。";
        RenderPlayback();
    }

    private void DeletePlaybackSet(object sender, RoutedEventArgs e)
    {
        if (_library.Sets.Count < 2)
        {
            _notice = "至少需要保留一个播放集。";
            RenderPlayback();
            return;
        }
        if (MessageBox.Show(this, $"删除「{_library.ActiveSetName}」及其中的歌单？", "删除播放集",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (!_library.TryDeleteActiveSet(out _libraryError))
        {
            RenderPlayback();
            return;
        }
        RefreshPlaybackSetSelector();
        ActivatePlaybackSet();
    }

    private async Task MonitorAsync(CancellationToken cancellationToken)
    {
        using var client = new LeagueClient();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                (_liveStage, _connection) = await Task.Run(() => client.PollAsync(cancellationToken), cancellationToken);
                if (!_demo)
                    ApplyStage(_liveStage);
                await Task.Delay(_liveStage == GameStage.Disconnected ? 2000 : 1000, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ApplyStage(GameStage stage)
    {
        bool stageChanged = _stage != stage;
        bool sameLobbyPlaylist = _stage is GameStage.Lobby or GameStage.Queue
            && stage is GameStage.Lobby or GameStage.Queue;
        _stage = stage;
        if (stageChanged && !sameLobbyPlaylist)
        {
            _notice = null;
            if (_previewSource is not null && (_settings.AutoPlay || _demo || stage == GameStage.InGame))
            {
                _previewSource = null;
                _player.Stop();
            }
            if (_settings.AutoPlay || _demo || stage == GameStage.InGame)
                StartAutomatic();
        }
        RenderStage();
    }

    private void StartAutomatic(bool force = false)
    {
        GameStage? source = _stage switch
        {
            GameStage.Lobby or GameStage.Queue => GameStage.Lobby,
            GameStage.Ban when !_demo && _library.Tracks(GameStage.Ban).Count == 0 => GameStage.Pick,
            GameStage.Ban or GameStage.Pick or GameStage.Results => _stage,
            _ => null
        };
        if (!force && _automaticSource == source && _previewSource is null)
            return;

        _automaticSource = source;
        _previewSource = null;
        if (source is not { } playlist)
        {
            _player.Stop();
            return;
        }

        if (_demo && _demoMusic?.TryGetValue(playlist, out var demoTrack) == true)
            _player.Start(new[] { demoTrack });
        else
            _player.StartRandom(_library.Tracks(playlist), playlist);
    }

    private async void ToggleDemo(object sender, RoutedEventArgs e)
    {
        if (_demo)
        {
            _demo = false;
            _previewSource = null;
            _automaticSource = null;
            _notice = null;
            _player.Stop();
            DemoButton.Content = "演示模式";
            DemoPanel.Visibility = Visibility.Collapsed;
            AutoPlayCheck.IsEnabled = true;
            AutoPlayCheck.IsChecked = _settings.AutoPlay;
            ApplyStage(_liveStage);
            if (_settings.AutoPlay)
                StartAutomatic();
            return;
        }

        DemoButton.IsEnabled = false;
        try
        {
            _demoMusic ??= await Task.Run(DemoMusic.Prepare);
            if (_closing)
                return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _notice = "无法准备演示音频。";
            RenderPlayback();
            return;
        }
        finally
        {
            DemoButton.IsEnabled = true;
        }

        _demo = true;
        _notice = null;
        DemoButton.Content = "退出演示";
        DemoPanel.Visibility = Visibility.Visible;
        AutoPlayCheck.IsChecked = true;
        AutoPlayCheck.IsEnabled = false;
        DemoStages.SelectedIndex = 0;
        ApplyStage(GameStage.Lobby);
        StartAutomatic(force: true);
    }

    private void DemoStageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_demo && DemoStages.SelectedItem is StageOption option)
            ApplyStage(option.Stage);
    }

    private void AutoPlayChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _demo || _settings.AutoPlay == (AutoPlayCheck.IsChecked == true))
            return;
        _settings.AutoPlay = AutoPlayCheck.IsChecked == true;
        _notice = null;
        ScheduleSave();
        if (_settings.AutoPlay)
            StartAutomatic(force: true);
        else if (_automaticSource is not null)
        {
            _automaticSource = null;
            _player.Stop();
        }
        RenderPlayback();
    }

    private void RenderStage()
    {
        StageLabel.Text = GameStages.Label(_stage);
        ConnectionLabel.Text = _demo ? "演示模式 · 模拟客户端" : _connection;
        StatusDot.Fill = _demo || _liveStage != GameStage.Disconnected ? ConnectedBrush : WaitingBrush;
        RenderPlayback();
    }

    private void RenderPlayback()
    {
        var track = _player.CurrentTrack;
        TrackLabel.Text = track is not null
            ? Path.GetFileNameWithoutExtension(track)
            : _stage == GameStage.InGame ? "对局中 · 音乐已停止" : "暂无播放";
        TrackLabel.ToolTip = track;
        PlayButton.Content = _player.IsPlaying ? "暂停" : "播放";
        PlayButton.IsEnabled = _stage != GameStage.InGame && (track is not null || TrackList.Items.Count > 0);
        PreviousButton.IsEnabled = NextButton.IsEnabled = track is not null;
        HintLabel.Text = _importing ? "正在导入音乐…" : _libraryError ?? _settingsError ?? _notice ?? _player.Error ?? (_demo
            ? "切换右上角的模拟阶段，试听内置音乐并体验自动停播。"
            : _stage == GameStage.Disconnected
                ? "登录英雄联盟后会自动连接。双击歌单里的歌曲也可以手动试听。"
                : _stage == GameStage.InGame
                    ? "退出对局后会自动切到结算歌单。"
                    : _settings.AutoPlay && track is null
                        ? "游戏当前阶段没有可播放的音乐。"
                        : "双击歌单里的歌曲可以手动试听。");
        RenderProgress();
    }

    private void RenderProgress()
    {
        var duration = _player.Duration;
        var position = _player.Position;
        TrackProgress.Value = duration > TimeSpan.Zero ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) : 0;
        TimeLabel.Text = $"{FormatTime(position)} / {FormatTime(duration)}";
    }

    private static string FormatTime(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private GameStage EditedPlaylist => (PlaylistList.SelectedItem as PlaylistRow)?.Stage ?? GameStage.Lobby;

    private void PlaylistChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
            return;
        _notice = null;
        _settings.SelectedPlaylist = EditedPlaylist;
        ScheduleSave();
        RenderPlaylist();
        RenderPlayback();
    }

    private void RenderPlaylist(string? selected = null)
    {
        var rows = _library.Tracks(EditedPlaylist)
            .Select(path => new TrackRow(path, !File.Exists(path))).ToArray();
        TrackList.ItemsSource = rows;
        TrackList.SelectedItem = rows.FirstOrDefault(row => row.Path == selected);
        int missingCount = rows.Count(row => row.IsMissing);
        PlaylistHeading.Text = $"{GameStages.PlaylistLabel(EditedPlaylist)}歌单 · {rows.Length} 首"
            + (missingCount > 0 ? $" · {missingCount} 首文件缺失" : string.Empty);
        EmptyPlaylist.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyPlaylistHint.Text = !_library.CanEdit
            ? "歌单文件读取失败，详见窗口底部提示。"
            : _library.HasTracks
            ? "左侧显示其他阶段的曲目数，也可将音频拖到这里。"
            : "点击「添加音乐」或将音频拖到这里。";
        RemoveButton.IsEnabled = TrackList.SelectedItem is not null;
        RelinkButton.IsEnabled = _library.CanEdit
            && TrackList.SelectedItem is TrackRow { IsMissing: true };
    }

    private void TrackSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RemoveButton.IsEnabled = TrackList.SelectedItem is not null;
        RelinkButton.IsEnabled = _library.CanEdit
            && TrackList.SelectedItem is TrackRow { IsMissing: true };
    }

    private void RelinkTrack(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not TrackRow { IsMissing: true } track || !_library.CanEdit)
            return;

        var stage = EditedPlaylist;
        var dialog = new OpenFileDialog
        {
            Title = $"为「{track.Title}」重新定位音频文件",
            Multiselect = false,
            Filter = AudioImporter.FileFilter
        };
        if (dialog.ShowDialog(this) != true)
            return;

        string replacement = Path.GetFullPath(dialog.FileName);
        if (!AudioImporter.IsPlayablePath(replacement) || !File.Exists(replacement))
        {
            _notice = "所选文件无法使用，请重新选择支持的音频文件。";
            RenderPlayback();
            return;
        }

        var tracks = _library.Tracks(stage).ToList();
        int index = tracks.FindIndex(path => string.Equals(path, track.Path, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return;

        int duplicateIndex = tracks.FindIndex(path => string.Equals(path, replacement, StringComparison.OrdinalIgnoreCase));
        string notice;
        if (duplicateIndex >= 0 && duplicateIndex != index)
        {
            tracks.RemoveAt(index);
            notice = "该文件已在当前歌单中，已移除失效条目并保留现有曲目。";
        }
        else
        {
            tracks[index] = replacement;
            notice = $"已将「{track.Title}」重新关联到所选文件。";
        }

        bool replacingCurrentTrack = (_previewSource == stage || (!_demo && _automaticSource == stage))
            && duplicateIndex < 0
            && string.Equals(_player.CurrentTrack, track.Path, StringComparison.OrdinalIgnoreCase);
        if (_library.TrySave(stage, tracks, out _libraryError))
        {
            if (replacingCurrentTrack)
                _player.Start(tracks, index);
            UpdatePlaylist(stage, replacement);
            _notice = notice;
            RenderPlayback();
        }
        else
            RenderPlayback();
    }

    private async void AddTracks(object sender, RoutedEventArgs e)
    {
        var stage = EditedPlaylist;
        var dialog = new OpenFileDialog
        {
            Title = $"添加音乐到{GameStages.PlaylistLabel(stage)}歌单",
            Multiselect = true,
            Filter = AudioImporter.FileFilter
        };
        if (dialog.ShowDialog(this) == true)
            await ImportTracksAsync(stage, dialog.FileNames);
    }

    private void AudioDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _library.CanEdit && !_importing && e.Data.GetData(DataFormats.FileDrop) is string[] paths
            && paths.Any(AudioImporter.IsPlayablePath)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void AudioDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            await ImportTracksAsync(EditedPlaylist, paths);
    }

    private async Task ImportTracksAsync(GameStage stage, string[] paths)
    {
        if (!_library.CanEdit || _importing)
            return;

        _importing = true;
        PlaybackSetCombo.IsEnabled = CreateSetButton.IsEnabled = DeleteSetButton.IsEnabled = false;
        AddTracksButton.IsEnabled = false;
        RenderPlayback();
        AudioImportResult result;
        try
        {
            var cancellationToken = _shutdown.Token;
            result = await Task.Run(() => AudioImporter.Import(paths, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException) when (_closing)
        {
            return;
        }
        finally
        {
            _importing = false;
            PlaybackSetCombo.IsEnabled = CreateSetButton.IsEnabled = _library.CanEdit;
            DeleteSetButton.IsEnabled = _library.CanEdit && _library.Sets.Count > 1;
            AddTracksButton.IsEnabled = true;
        }

        if (_closing)
            return;

        var tracks = _library.Tracks(stage);
        var existing = new HashSet<string>(tracks, StringComparer.OrdinalIgnoreCase);
        var added = result.Tracks.Where(existing.Add).ToArray();
        if (added.Length > 0)
        {
            if (!_library.TrySave(stage, tracks.Concat(added).ToList(), out _libraryError))
            {
                RenderPlayback();
                return;
            }
            UpdatePlaylist(stage, added[0]);
        }

        _notice = added.Length == 0 ? "没有添加新曲目。" : $"已保存 {added.Length} 首到{GameStages.PlaylistLabel(stage)}歌单。";
        if (result.Errors.Count > 0)
            _notice += $" {result.Errors.Count} 个文件导入失败。{result.Errors[0]}";
        RenderPlayback();
    }

    private void ShowAbout(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "BP Music isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.",
            "关于 BP Music", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RemoveTrack(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not TrackRow track)
            return;
        var stage = EditedPlaylist;
        var updated = _library.Tracks(stage).Where(path => path != track.Path).ToList();
        if (_library.TrySave(stage, updated, out _libraryError))
            UpdatePlaylist(stage, null);
        else
            RenderPlayback();
    }

    private void UpdatePlaylist(GameStage stage, string? selected)
    {
        _notice = null;
        _playlists.First(row => row.Stage == stage).TrackCount = _library.Tracks(stage).Count;
        if (stage == EditedPlaylist)
            RenderPlaylist(selected);
        bool banSourceChanged = _stage == GameStage.Ban && stage == GameStage.Ban;
        if (!_demo && _settings.AutoPlay && _previewSource is null
            && (stage == _automaticSource || banSourceChanged))
        {
            if (banSourceChanged && (_library.Tracks(GameStage.Ban).Count == 0
                || _automaticSource != GameStage.Ban))
                StartAutomatic();
            else
                _player.UpdateTracks(_library.Tracks(stage), randomStage: stage);
        }
        else if (_previewSource == stage)
        {
            _player.UpdateTracks(_library.Tracks(stage));
        }
        RenderPlayback();
    }

    private void TrackDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(TrackList, source) is ListBoxItem)
            PlaySelected();
    }

    private void TrackKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        PlaySelected();
        e.Handled = true;
    }

    private void PlaySelected()
    {
        if (_stage == GameStage.InGame || TrackList.Items.Count == 0)
            return;
        _notice = null;
        _previewSource = EditedPlaylist;
        _automaticSource = null;
        _player.Start(_library.Tracks(EditedPlaylist), Math.Max(0, TrackList.SelectedIndex));
    }

    private void ToggleTrack(object sender, RoutedEventArgs e)
    {
        if (_player.CurrentTrack is null)
            PlaySelected();
        else
            _player.Toggle();
    }

    private void PreviousTrack(object sender, RoutedEventArgs e) => _player.Step(-1);

    private void NextTrack(object sender, RoutedEventArgs e) => _player.Step(1);

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready)
            return;
        _settings.Volume = e.NewValue / 100;
        VolumeLabel.Text = $"{e.NewValue:0}%";
        _player.SetVolume(_settings.Volume);
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettings()
    {
        _saveTimer.Stop();
        if (!_dirty)
            return;
        try
        {
            _settings.Save();
            _dirty = false;
            _settingsError = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settingsError = "无法保存播放器偏好。";
        }
        if (!_closing)
            RenderPlayback();
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        SaveSettings();
        if (_dirty && MessageBox.Show(this, "播放器偏好还未保存。仍要关闭播放器吗？", "保存失败",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        _closing = true;
        _shutdown.Cancel();
        _playbackTimer.Stop();
        _player.Dispose();
    }
}
