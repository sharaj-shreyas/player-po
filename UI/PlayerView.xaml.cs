using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PlayerPo.Core;
using PlayerPo.Core.Mpv;

namespace PlayerPo.UI;

public partial class PlayerView : UserControl
{
    private static readonly double[] SpeedSteps = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 3, 4 };
    private static readonly string[] Tabs = { "Playback", "Audio", "Subtitles", "Video", "Info" };
    private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xE0, 0x80, 0x7A));
    private static readonly Brush FloatingBarBrush = Frozen(Color.FromArgb(0xE6, 0x16, 0x19, 0x1F));

    // 10-band equalizer, same bands and presets as VLC (gains in dB)
    private static readonly int[] EqBands = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private static readonly (string Name, double[] Gains)[] EqPresets =
    {
        ("Flat", new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
        ("Classical", new[] { 0, 0, 0, 0, 0, 0, -7.2, -7.2, -7.2, -9.6 }),
        ("Club", new[] { 0, 0, 8, 5.6, 5.6, 5.6, 3.2, 0, 0, 0 }),
        ("Dance", new[] { 9.6, 7.2, 2.4, 0, 0, -5.6, -7.2, -7.2, 0, 0 }),
        ("Full bass", new[] { -8, 9.6, 9.6, 5.6, 1.6, -4, -8, -10.4, -11.2, -11.2 }),
        ("Bass and treble", new[] { 7.2, 5.6, 0, -7.2, -4.8, 1.6, 8, 11.2, 12, 12 }),
        ("Full treble", new[] { -9.6, -9.6, -9.6, -4, 2.4, 11.2, 16, 16, 16, 16.8 }),
        ("Headphones", new[] { 4.8, 11.2, 5.6, -3.2, -2.4, 1.6, 4.8, 9.6, 12.8, 14.4 }),
        ("Large hall", new[] { 10.4, 10.4, 5.6, 5.6, 0, -4.8, -4.8, -4.8, 0, 0 }),
        ("Live", new[] { -4.8, 0, 4, 5.6, 5.6, 5.6, 4, 2.4, 2.4, 2.4 }),
        ("Party", new[] { 7.2, 7.2, 0, 0, 0, 0, 0, 0, 7.2, 7.2 }),
        ("Pop", new[] { -1.6, 4.8, 7.2, 8, 5.6, 0, -2.4, -2.4, -1.6, -1.6 }),
        ("Reggae", new[] { 0, 0, 0, -5.6, 0, 6.4, 6.4, 0, 0, 0 }),
        ("Rock", new[] { 8, 4.8, -5.6, -8, -3.2, 4, 8.8, 11.2, 11.2, 11.2 }),
        ("Ska", new[] { -2.4, -4.8, -4, 0, 4, 5.6, 8.8, 9.6, 11.2, 9.6 }),
        ("Soft", new[] { 4.8, 1.6, 0, -2.4, 0, 4, 8, 9.6, 11.2, 12 }),
        ("Soft rock", new[] { 4, 4, 2.4, 0, -4, -5.6, -3.2, 0, 2.4, 8.8 }),
        ("Techno", new[] { 8, 5.6, 0, -5.6, -4.8, 0, 8, 9.6, 9.6, 8.8 }),
    };

    private readonly DispatcherTimer _timer;
    private MpvPlayer? _player;
    private FramePreviewer? _previewer;
    private ProtienpoFile? _current;
    private bool _dragging;
    private bool _updating;
    private bool _isFullscreen;
    private bool _wasEof;
    private bool _showRemaining;
    private string _flyoutTab = "Playback";
    private DateTime _flyoutClosedAt;

    // Mouse on the video + auto-hiding controls
    private readonly DispatcherTimer _clickTimer;
    private readonly DispatcherTimer _hideTimer;
    private VideoOverlay? _overlay;
    private Point _lastMouse = new(double.NaN, double.NaN);

    // Video settings kept for this session and applied to every file
    private string _aspect = "no";
    private string _fit = "fit";
    private bool _deinterlace;

    public PlayerView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshUi();
        Flyout.Closed += (_, _) => _flyoutClosedAt = DateTime.UtcNow;

        // Single click waits briefly so a double-click can cancel it.
        _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(230) };
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            TogglePlay();
        };

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hideTimer.Tick += (_, _) => HideChrome();
    }

    public AppSettings Settings { get; set; } = new();

    public event EventHandler? CloseRequested;
    public event EventHandler? FullscreenToggleRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? PreviousRequested;

    public bool IsFlyoutOpen => Flyout.IsOpen;

    public void CloseFlyout() => Flyout.IsOpen = false;

    public bool IsFullscreen
    {
        get => _isFullscreen;
        set
        {
            _isFullscreen = value;
            Header.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            FullscreenButton.Content = value ? "" : "";
        }
    }

    // =====================================================================
    // Lifecycle
    // =====================================================================

    /// <param name="loop">Loop forever (used for GIFs and images shown through mpv).</param>
    public async Task OpenAsync(ProtienpoFile file, bool loop = false)
    {
        if (_current is not null) SavePosition();
        _current = file;
        TitleText.Text = file.Title;
        ShowMessage("");
        Visibility = Visibility.Visible;

        // Let layout run so the video window exists before mpv attaches to it.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!EnsurePlayer()) return;

        double resume = 0;
        if (Settings.RememberPosition && Settings.Positions.TryGetValue(KeyOf(file), out double saved))
            resume = saved;

        // Seek bar previews: a second, hidden, paused mpv on the same file (videos only).
        _previewer?.Dispose();
        _previewer = null;
        SeekPreviewImage.Source = null;
        if (file.Kind == MediaKind.Video)
        {
            _previewer = new FramePreviewer(ProtienpoProtocol.UrlFor(file));
            _previewer.FrameReady += (_, frame) => Dispatcher.InvokeAsync(() =>
            {
                if (SeekPreview.IsOpen) SeekPreviewImage.Source = frame;
            });
        }

        _player!.SetProperty("start", resume > 0 ? MpvPlayer.Num(resume) : "none");
        _player.SetProperty("loop-file", loop ? "inf" : "no");
        _player.Load(ProtienpoProtocol.UrlFor(file));
        _player.SetPause(false);
        _wasEof = false;

        if (resume > 0)
        {
            string text = $"Resumed at {FormatTime(resume)}. Press 0 to start over.";
            ShowMessage(text, error: false);
            _player.ShowText(text, 3000);
        }

        _timer.Start();
        EnsureOverlay();
        QueueOverlayUpdate();
        if (Flyout.IsOpen) BuildFlyout();
    }

    /// <summary>Stops playback and releases the file. mpv stays alive for the next open.</summary>
    public void Stop()
    {
        SavePosition();
        Settings.Save();
        _timer.Stop();
        _hideTimer.Stop();
        _clickTimer.Stop();
        Flyout.IsOpen = false;
        SeekPreview.IsOpen = false;
        _previewer?.Dispose();
        _previewer = null;
        _player?.Stop();
        _current = null;
        _overlay?.Hide();
    }

    /// <summary>Call when the app closes.</summary>
    public void Shutdown()
    {
        SavePosition();
        _timer.Stop();
        _overlay?.Close();
        _overlay = null;
        _previewer?.Dispose();
        _previewer = null;
        _player?.Dispose();
        _player = null;
    }

    private bool EnsurePlayer()
    {
        if (_player is not null) return true;

        if (Video.VideoHandle == IntPtr.Zero)
        {
            ShowMessage("Video surface isn't ready, try again.");
            return false;
        }

        try
        {
            _player = new MpvPlayer(Video.VideoHandle);
            _player.EndFile += error => Dispatcher.InvokeAsync(() =>
            {
                if (error is not null) ShowMessage($"Couldn't play this file: {error}");
            });
            _player.Log += message => System.Diagnostics.Debug.WriteLine("mpv " + message);
            _player.SetVolume(Settings.Volume);
            _player.SetProperty("sub-scale", MpvPlayer.Num(Settings.SubtitleScale));
            ApplyAudioFilters();
            return true;
        }
        catch (DllNotFoundException)
        {
            ShowMessage("libmpv-2.dll not found. Put it in the native folder and rebuild.");
        }
        catch (BadImageFormatException)
        {
            ShowMessage("libmpv-2.dll is not the 64-bit (x86_64) build.");
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't start the player: " + ex.Message);
        }
        return false;
    }

    private static string KeyOf(ProtienpoFile file) => Path.GetFileNameWithoutExtension(file.FilePath);

    private void SavePosition()
    {
        if (_player is null || _current is null) return;

        string key = KeyOf(_current);
        double position = _player.TimePos, duration = _player.Duration;
        if (Settings.RememberPosition && duration > 60 && position > 15 && position < duration - 15)
        {
            Settings.Positions[key] = Math.Round(position, 1);
            Settings.Durations[key] = Math.Round(duration, 1);
        }
        else
        {
            Settings.Positions.Remove(key);
            Settings.Durations.Remove(key);
        }
        if (position > 5) Settings.LastPlayed[key] = DateTime.UtcNow.Ticks;

        Settings.Volume = _player.Volume;
    }

    private void ShowMessage(string text, bool error = true)
    {
        MessageText.Text = text;
        MessageText.Foreground = error ? ErrorBrush : (Brush)FindResource("MutedBrush");
    }

    /// <summary>On-screen text over the video.</summary>
    public void Osd(string text) => _player?.ShowText(text);

    // =====================================================================
    // Control bar refresh (polls player state 5x a second)
    // =====================================================================

    private void RefreshUi()
    {
        if (_player is null) return;

        double duration = _player.Duration;
        double position = _player.TimePos;
        double volume = _player.Volume;

        _updating = true;
        SeekSlider.Maximum = duration > 0 ? duration : 1;
        if (!_dragging) SeekSlider.Value = Math.Clamp(position, 0, SeekSlider.Maximum);
        if (!VolumeSlider.IsMouseCaptureWithin) VolumeSlider.Value = Math.Clamp(volume, 0, 200);
        _updating = false;

        if (!_dragging) PositionText.Text = FormatTime(position);
        DurationText.Text = _showRemaining && duration > 0 ? "-" + FormatTime(duration - position) : FormatTime(duration);
        PlayPauseButton.Content = _player.Paused || _player.EofReached ? "" : "";
        MuteButton.Content = _player.Muted || volume <= 0 ? "" : "";
        VolumeText.Text = $"{volume:0}%";
        SpeedButton.Content = $"{_player.Speed:0.##}x";

        // Autoplay the next item when this one ends (unless looping).
        bool eof = _player.EofReached;
        if (eof && !_wasEof && Settings.AutoplayNext && _player.GetString("loop-file") is "no" or null)
            NextRequested?.Invoke(this, EventArgs.Empty);
        _wasEof = eof;
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // =====================================================================
    // Actions and keyboard shortcuts (VLC-style, with on-screen messages)
    // =====================================================================

    public void TogglePlay()
    {
        if (_player is null) return;
        if (_player.EofReached)
        {
            _player.SeekAbsolute(0);
            _player.SetPause(false);
        }
        else
        {
            _player.TogglePause();
        }
    }

    public void ChangeVolume(int delta) =>
        _player?.CommandString($"osd-msg add volume {delta.ToString(CultureInfo.InvariantCulture)}");

    private void Mpv(string command) => _player?.CommandString(command);

    /// <summary>Keyboard shortcuts, routed from the main window. Returns true if handled.</summary>
    public bool HandleKey(Key key)
    {
        if (key >= Key.D0 && key <= Key.D9) { Mpv($"osd-msg-bar seek {(key - Key.D0) * 10} absolute-percent"); return true; }
        if (key >= Key.NumPad0 && key <= Key.NumPad9) { Mpv($"osd-msg-bar seek {(key - Key.NumPad0) * 10} absolute-percent"); return true; }

        switch (key)
        {
            case Key.Space: TogglePlay(); return true;
            case Key.Left: Mpv("osd-msg-bar seek -5"); return true;
            case Key.Right: Mpv("osd-msg-bar seek 5"); return true;
            case Key.Up: ChangeVolume(5); return true;
            case Key.Down: ChangeVolume(-5); return true;
            case Key.M: Mpv("osd-msg cycle mute"); return true;
            case Key.F: FullscreenToggleRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.OemOpenBrackets: Mpv("osd-msg add speed -0.1"); return true;
            case Key.OemCloseBrackets: Mpv("osd-msg add speed 0.1"); return true;
            case Key.OemPlus: Mpv("osd-msg set speed 1"); return true;
            case Key.OemPeriod: Mpv("frame-step"); return true;
            case Key.OemComma: Mpv("frame-back-step"); return true;
            case Key.N: NextRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.P: PreviousRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.V: Mpv("osd-msg cycle sub"); return true;
            case Key.B: Mpv("osd-msg cycle audio"); return true;
            case Key.G: Mpv("osd-msg add sub-delay -0.05"); return true;
            case Key.H: Mpv("osd-msg add sub-delay 0.05"); return true;
            case Key.J: Mpv("osd-msg add audio-delay -0.05"); return true;
            case Key.K: Mpv("osd-msg add audio-delay 0.05"); return true;
            case Key.L: Mpv("osd-msg cycle-values loop-file inf no"); return true;
            case Key.I: OpenFlyout("Info"); return true;
            case Key.Escape:
                if (Flyout.IsOpen) Flyout.IsOpen = false;
                else if (IsFullscreen) FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlay();
    private void Back10_Click(object sender, RoutedEventArgs e) => Mpv("osd-msg-bar seek -10");
    private void Forward10_Click(object sender, RoutedEventArgs e) => Mpv("osd-msg-bar seek 10");
    private void Previous_Click(object sender, RoutedEventArgs e) => PreviousRequested?.Invoke(this, EventArgs.Empty);
    private void Next_Click(object sender, RoutedEventArgs e) => NextRequested?.Invoke(this, EventArgs.Empty);
    private void Mute_Click(object sender, RoutedEventArgs e) => Mpv("osd-msg cycle mute");
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
    private void Duration_Click(object sender, MouseButtonEventArgs e) => _showRemaining = !_showRemaining;

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (_player is null) return;
        double current = _player.Speed;
        double next = SpeedSteps.FirstOrDefault(s => s > current + 0.01, SpeedSteps[0]);
        _player.SetSpeed(next);
        Osd($"Speed {next:0.##}x");
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        PositionText.Text = FormatTime(e.NewValue);
        if (!_dragging) _player?.SeekAbsolute(e.NewValue); // click on the bar
    }

    private void Seek_DragStarted(object sender, DragStartedEventArgs e) => _dragging = true;

    private DateTime _lastPreviewRequest;

    /// <summary>Hovering the seek bar shows the frame and time under the pointer.</summary>
    private void Seek_MouseMove(object sender, MouseEventArgs e)
    {
        if (_player is null || _player.Duration <= 0) return;

        double x = Math.Clamp(e.GetPosition(SeekSlider).X, 0, SeekSlider.ActualWidth);
        double time = SeekSlider.ActualWidth > 0 ? x / SeekSlider.ActualWidth * _player.Duration : 0;

        bool hasPicture = _previewer is not null;
        SeekPreviewFrameBox.Visibility = hasPicture ? Visibility.Visible : Visibility.Collapsed;
        SeekPreviewTime.Text = FormatTime(time);

        double popupWidth = hasPicture ? 266 : 60;
        SeekPreview.HorizontalOffset = x - popupWidth / 2;
        SeekPreview.VerticalOffset = -(hasPicture ? 182 : 34) - 6;
        SeekPreview.IsOpen = true;

        // A few requests a second is plenty; the previewer only serves the newest anyway.
        if (hasPicture && (DateTime.UtcNow - _lastPreviewRequest).TotalMilliseconds > 60)
        {
            _lastPreviewRequest = DateTime.UtcNow;
            _previewer!.Request(time);
        }
    }

    private void Seek_MouseLeave(object sender, MouseEventArgs e) => SeekPreview.IsOpen = false;

    private void Seek_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _dragging = false;
        _player?.SeekAbsolute(SeekSlider.Value);
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        _player?.SetVolume(e.NewValue);
        VolumeText.Text = $"{e.NewValue:0}%";
    }

    // =====================================================================
    // Settings panel
    // =====================================================================

    private void Settings_Click(object sender, RoutedEventArgs e) => ToggleFlyout(_flyoutTab);
    private void Subtitles_Click(object sender, RoutedEventArgs e) => ToggleFlyout("Subtitles");

    private void ToggleFlyout(string tab)
    {
        // The click that closed the popup (StaysOpen=False) shouldn't reopen it.
        if (Flyout.IsOpen || (DateTime.UtcNow - _flyoutClosedAt).TotalMilliseconds < 250)
        {
            Flyout.IsOpen = false;
            return;
        }
        OpenFlyout(tab);
    }

    private void OpenFlyout(string tab)
    {
        if (_player is null) return;
        _flyoutTab = tab;
        BuildFlyout();
        Flyout.IsOpen = true;
    }

    private void BuildFlyout()
    {
        FlyoutTabs.Children.Clear();
        foreach (string tab in Tabs)
        {
            var chip = new RadioButton
            {
                Content = tab,
                Style = (Style)FindResource("ChipStyle"),
                GroupName = "PlayerFlyoutTabs",
                IsChecked = tab == _flyoutTab,
                Focusable = false,
                Margin = new Thickness(0, 0, 6, 6),
            };
            chip.Checked += (_, _) =>
            {
                _flyoutTab = tab;
                BuildFlyoutBody();
            };
            FlyoutTabs.Children.Add(chip);
        }
        BuildFlyoutBody();
    }

    private void BuildFlyoutBody()
    {
        FlyoutBody.Children.Clear();
        if (_player is not { } player)
        {
            AddNote("Nothing is playing.");
            return;
        }

        switch (_flyoutTab)
        {
            case "Playback": BuildPlaybackTab(player); break;
            case "Audio": BuildAudioTab(player); break;
            case "Subtitles": BuildSubtitlesTab(player); break;
            case "Video": BuildVideoTab(player); break;
            default: BuildInfoTab(player); break;
        }
    }

    // ---------- Playback ----------

    private void BuildPlaybackTab(MpvPlayer p)
    {
        AddHeader("Speed");
        double speed = p.Speed;
        AddChoices(SpeedSteps.Select(s => ($"{s:0.##}x", s)), s => Math.Abs(speed - s) < 0.01, s => p.SetSpeed(s));
        AddNote("[ and ] change speed in small steps, = resets it.");

        int chapterCount = p.GetInt("chapter-list/count") ?? 0;
        if (chapterCount > 0)
        {
            AddHeader("Chapters");
            int currentChapter = p.GetInt("chapter") ?? -1;
            var chapters = Enumerable.Range(0, chapterCount).Select(i =>
            {
                string title = p.GetString($"chapter-list/{i}/title") is { Length: > 0 } t ? t : $"Chapter {i + 1}";
                double time = p.GetDouble($"chapter-list/{i}/time") ?? 0;
                return ($"{title} · {FormatTime(time)}", i);
            });
            AddChoices(chapters, i => i == currentChapter, i => p.SetProperty("chapter", i.ToString(CultureInfo.InvariantCulture)));
        }

        AddHeader("Loop");
        bool loopFile = p.GetString("loop-file") is { } lf && lf != "no";
        AddToggles(("Loop this file (L)", loopFile, on => p.SetProperty("loop-file", on ? "inf" : "no")));

        double? a = p.GetDouble("ab-loop-a"), b = p.GetDouble("ab-loop-b");
        AddNote($"A-B repeat:  A = {(a is { } av ? FormatTime(av) : "not set")},  B = {(b is { } bv ? FormatTime(bv) : "not set")}");
        AddButtons(
            ("Set A here", () => { p.SetProperty("ab-loop-a", MpvPlayer.Num(p.TimePos)); BuildFlyoutBody(); }),
            ("Set B here", () => { p.SetProperty("ab-loop-b", MpvPlayer.Num(p.TimePos)); BuildFlyoutBody(); }),
            ("Clear A-B", () => { p.SetProperty("ab-loop-a", "no"); p.SetProperty("ab-loop-b", "no"); BuildFlyoutBody(); }));

        AddHeader("Frame by frame");
        AddButtons(
            ("Previous frame  ( , )", () => p.Command("frame-back-step")),
            ("Next frame  ( . )", () => p.Command("frame-step")));

        AddHeader("Behaviour");
        var window = Window.GetWindow(this);
        AddToggles(
            ("Play next automatically", Settings.AutoplayNext, on => { Settings.AutoplayNext = on; Settings.Save(); }),
            ("Remember position", Settings.RememberPosition, on => { Settings.RememberPosition = on; Settings.Save(); }),
            ("Always on top", window?.Topmost == true, on => { if (window is not null) window.Topmost = on; }));

        AddHeader("Snapshot");
        AddButtons(("Save current frame as image…", TakeSnapshot));
    }

    private void TakeSnapshot()
    {
        if (_player is null || _current is null) return;
        Flyout.IsOpen = false;

        string safeTitle = string.Concat(_current.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = "Save snapshot",
            Filter = "PNG image|*.png|JPEG image|*.jpg",
            FileName = $"{safeTitle} {FormatTime(_player.TimePos).Replace(':', '.')}.png",
        };
        if (dialog.ShowDialog() == true)
        {
            _player.Command("screenshot-to-file", dialog.FileName, "video");
            Osd("Snapshot saved");
        }
    }

    // ---------- Audio ----------

    private void BuildAudioTab(MpvPlayer p)
    {
        var tracks = p.GetTracks().Where(t => t.Type == "audio").ToList();
        AddHeader("Audio track (B to cycle)");
        if (tracks.Count == 0) AddNote("No audio in this file.");
        else AddTrackChoices(tracks, "aid", p);

        AddHeader("Volume");
        AddSlider("Volume", 0, 200, 1, p.Volume, v => $"{v:0}%", v => p.SetVolume(v), 100);
        AddNote("Above 100% boosts the volume. Very high values can distort.");

        AddHeader("Sync");
        AddSlider("Audio delay", -5, 5, 0.05, p.GetDouble("audio-delay") ?? 0,
            v => $"{v:+0.00;-0.00;0.00} s", v => p.SetProperty("audio-delay", MpvPlayer.Num(v)), 0);
        AddNote("J and K shift audio by 50 ms.");

        AddHeader("Channels");
        string channels = p.GetString("audio-channels") ?? "auto-safe";
        AddChoices(new[] { ("Auto", "auto-safe"), ("Stereo", "stereo"), ("Mono", "mono") },
            c => channels.StartsWith(c, StringComparison.Ordinal), c => p.SetProperty("audio-channels", c));

        AddHeader("Equalizer");
        AddToggles(
            ("Equalizer on", Settings.EqualizerOn, on => { Settings.EqualizerOn = on; ApplyAudioFilters(); }),
            ("Normalize loudness", Settings.Normalize, on => { Settings.Normalize = on; ApplyAudioFilters(); }));
        AddChoices(EqPresets.Select(preset => (preset.Name, preset.Name)),
            name => name == Settings.EqualizerPreset,
            name =>
            {
                double[] gains = EqPresets.First(preset => preset.Name == name).Gains;
                Array.Copy(gains, Settings.Equalizer, EqBands.Length);
                Settings.EqualizerPreset = name;
                Settings.EqualizerOn = true;
                ApplyAudioFilters();
                BuildFlyoutBody(); // move the sliders to the preset
            });
        AddSlider("Preamp", -20, 20, 0.5, Settings.Preamp, Db, v => { Settings.Preamp = v; ApplyAudioFilters(); }, 0);
        for (int i = 0; i < EqBands.Length; i++)
        {
            int band = i;
            AddSlider(BandLabel(EqBands[band]), -20, 20, 0.5, Settings.Equalizer[band], Db, v =>
            {
                Settings.Equalizer[band] = v;
                Settings.EqualizerPreset = "Custom";
                Settings.EqualizerOn = true;
                ApplyAudioFilters();
            }, 0);
        }
        AddNote("Normalize evens out quiet dialogue and loud scenes. Lower the preamp if boosted bands crackle.");
    }

    private static string BandLabel(int hz) => hz >= 1000 ? $"{hz / 1000} kHz" : $"{hz} Hz";

    private static string Db(double v) => $"{v:+0.#;-0.#;0} dB";

    private void ApplyAudioFilters()
    {
        var filters = new List<string>();
        if (Settings.Normalize) filters.Add("lavfi=[dynaudnorm=f=150:g=15]");

        if (Settings.EqualizerOn)
        {
            var chain = new List<string>();
            if (Settings.Preamp != 0) chain.Add($"volume={MpvPlayer.Num(Settings.Preamp)}dB");
            for (int i = 0; i < EqBands.Length; i++)
            {
                double gain = Settings.Equalizer[i];
                if (gain != 0) chain.Add($"equalizer=f={EqBands[i]}:t=o:w=1:g={MpvPlayer.Num(gain)}");
            }
            if (chain.Count > 0) filters.Add($"lavfi=[{string.Join(",", chain)}]");
        }

        _player?.SetProperty("af", string.Join(",", filters));
    }

    // ---------- Subtitles ----------

    private void BuildSubtitlesTab(MpvPlayer p)
    {
        var tracks = p.GetTracks().Where(t => t.Type == "sub").ToList();
        AddHeader("Subtitle track (V to cycle)");
        if (tracks.Count == 0) AddNote("No subtitles in this file. You can load a .srt / .ass file.");
        else AddTrackChoices(tracks, "sid", p);
        AddButtons(("Load subtitle file…", LoadSubtitleFile));

        AddHeader("Timing");
        AddSlider("Delay", -10, 10, 0.05, p.GetDouble("sub-delay") ?? 0,
            v => $"{v:+0.00;-0.00;0.00} s", v => p.SetProperty("sub-delay", MpvPlayer.Num(v)), 0);
        AddNote("G and H shift subtitles by 50 ms.");

        AddHeader("Look");
        AddSlider("Size", 0.5, 3, 0.05, p.GetDouble("sub-scale") ?? 1, v => $"{v:0.00}x", v =>
        {
            p.SetProperty("sub-scale", MpvPlayer.Num(v));
            Settings.SubtitleScale = v;
        }, 1);
        AddSlider("Position", 0, 150, 1, p.GetDouble("sub-pos") ?? 100, v => $"{v:0}",
            v => p.SetProperty("sub-pos", MpvPlayer.Num(v)), 100);
        AddNote("Position 100 is the bottom of the video; lower moves subtitles up.");
    }

    private async void LoadSubtitleFile()
    {
        if (_player is null) return;
        Flyout.IsOpen = false;

        var dialog = new OpenFileDialog
        {
            Title = "Load subtitles",
            Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;

        _player.Command("sub-add", dialog.FileName, "select");
        Osd("Subtitles loaded");
        await Task.Delay(300); // let mpv add the track before we list tracks again
        OpenFlyout("Subtitles");
    }

    // ---------- Video ----------

    private void BuildVideoTab(MpvPlayer p)
    {
        AddHeader("Aspect ratio");
        AddChoices(new[] { ("Default", "no"), ("16:9", "16:9"), ("4:3", "4:3"), ("21:9", "2.33"), ("2.35:1", "2.35"), ("1:1", "1:1"), ("5:4", "5:4") },
            v => v == _aspect, v => { _aspect = v; p.SetProperty("video-aspect-override", v); });

        AddHeader("Fit to window");
        AddChoices(new[] { ("Fit", "fit"), ("Fill (crop edges)", "fill"), ("Stretch", "stretch") },
            v => v == _fit, v => { _fit = v; ApplyFit(p); });

        AddHeader("Zoom and rotate");
        AddSlider("Zoom", -1, 2, 0.05, p.GetDouble("video-zoom") ?? 0, v => $"{Math.Pow(2, v) * 100:0}%",
            v => p.SetProperty("video-zoom", MpvPlayer.Num(v)), 0);
        int rotation = p.GetInt("video-rotate") ?? 0;
        AddChoices(new[] { ("0°", 0), ("90°", 90), ("180°", 180), ("270°", 270) },
            r => r == rotation, r => p.SetProperty("video-rotate", r.ToString(CultureInfo.InvariantCulture)));

        AddHeader("Picture");
        foreach (var (label, property) in new[] { ("Brightness", "brightness"), ("Contrast", "contrast"),
                     ("Saturation", "saturation"), ("Gamma", "gamma"), ("Hue", "hue") })
        {
            AddSlider(label, -100, 100, 1, p.GetDouble(property) ?? 0, v => $"{v:0}",
                v => p.SetProperty(property, MpvPlayer.Num(v)), 0);
        }

        AddHeader("Other");
        AddToggles(("Deinterlace", _deinterlace, on => { _deinterlace = on; p.SetProperty("deinterlace", on ? "yes" : "no"); }));
        AddButtons(("Reset all video settings", () => ResetVideo(p)));
    }

    private void ApplyFit(MpvPlayer p)
    {
        p.SetProperty("keepaspect", _fit == "stretch" ? "no" : "yes");
        p.SetProperty("panscan", _fit == "fill" ? "1" : "0");
    }

    private void ResetVideo(MpvPlayer p)
    {
        _aspect = "no";
        _fit = "fit";
        _deinterlace = false;
        p.SetProperty("video-aspect-override", "no");
        ApplyFit(p);
        p.SetProperty("video-zoom", "0");
        p.SetProperty("video-rotate", "0");
        foreach (string prop in new[] { "brightness", "contrast", "saturation", "gamma", "hue" })
            p.SetProperty(prop, "0");
        p.SetProperty("deinterlace", "no");
        BuildFlyoutBody();
    }

    // ---------- Info ----------

    private void BuildInfoTab(MpvPlayer p)
    {
        AddHeader("File");
        AddInfo("Title", _current?.Title);
        AddInfo("Original name", _current?.OriginalName);
        if (_current is not null) AddInfo("Size", LibraryItem.FormatSize(_current.PayloadLength));
        AddInfo("Container", p.GetString("file-format"));
        if (p.Duration > 0) AddInfo("Duration", FormatTime(p.Duration));

        string? width = p.GetString("width"), height = p.GetString("height");
        if (width is not null)
        {
            AddHeader("Video");
            AddInfo("Codec", p.GetString("video-codec"));
            AddInfo("Resolution", $"{width} × {height}");
            if (p.GetDouble("container-fps") is { } fps) AddInfo("Frame rate", $"{fps:0.###} fps");
            AddInfo("Bitrate", Bitrate(p.GetDouble("video-bitrate")));
            AddInfo("Hardware decoding", p.GetString("hwdec-current") is { Length: > 0 } hw and not "no" ? hw : "off");
        }

        if (p.GetString("audio-codec-name") is not null)
        {
            AddHeader("Audio");
            AddInfo("Codec", p.GetString("audio-codec-name"));
            if (p.GetInt("audio-params/samplerate") is { } rate) AddInfo("Sample rate", $"{rate:N0} Hz");
            AddInfo("Channels", p.GetString("audio-params/channel-count"));
            AddInfo("Bitrate", Bitrate(p.GetDouble("audio-bitrate")));
        }
    }

    private static string? Bitrate(double? bitsPerSecond) => bitsPerSecond switch
    {
        null or <= 0 => null,
        >= 1_000_000 => $"{bitsPerSecond / 1_000_000:0.0} Mbps",
        _ => $"{bitsPerSecond / 1000:0} kbps",
    };

    // =====================================================================
    // Video overlay: click to pause, double-click fullscreen, auto-hide
    // =====================================================================

    private void EnsureOverlay()
    {
        if (_overlay is not null) return;
        var window = Window.GetWindow(this);
        if (window is null) return;

        _overlay = new VideoOverlay(window);
        _overlay.MouseLeftButtonDown += Overlay_MouseLeftButtonDown;
        _overlay.MouseRightButtonUp += (_, e) =>
        {
            if (IsOverFloatingControls()) return;
            OpenFlyout(_flyoutTab);
            e.Handled = true;
        };
        _overlay.MouseMove += (_, e) =>
        {
            Point position = e.GetPosition(_overlay);
            if (position == _lastMouse) return; // ignore fake moves caused by layout changes
            _lastMouse = position;
            ShowChrome();
        };
        _overlay.MouseWheel += (_, e) =>
        {
            if (Flyout.IsOpen) return;
            ChangeVolume(e.Delta > 0 ? 5 : -5);
            e.Handled = true;
        };
        _overlay.PreviewKeyDown += (_, e) =>
        {
            if (HandleKey(e.Key)) e.Handled = true;
        };

        window.LocationChanged += (_, _) => UpdateOverlay();
        window.StateChanged += (_, _) => QueueOverlayUpdate();
        Video.SizeChanged += (_, _) => UpdateOverlay();
        IsVisibleChanged += (_, _) => QueueOverlayUpdate();
    }

    private void UpdateOverlay()
    {
        if (_overlay is null) return;
        if (Visibility != Visibility.Visible || !IsVisible || _current is null)
        {
            _overlay.Hide();
            return;
        }
        _overlay.Cover(Video);
    }

    private void QueueOverlayUpdate() => Dispatcher.InvokeAsync(UpdateOverlay, DispatcherPriority.Loaded);

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsOverFloatingControls()) return;

        Window.GetWindow(this)?.Activate(); // keep keyboard focus in the main window
        _clickTimer.Stop();
        if (e.ClickCount >= 2)
            FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
        else
            _clickTimer.Start();
        e.Handled = true;
    }

    private bool IsOverFloatingControls() =>
        _overlay is not null
        && ReferenceEquals(Controls.Parent, _overlay.Root)
        && Controls.Visibility == Visibility.Visible
        && Controls.IsMouseOver;

    /// <summary>In fullscreen the control bar floats over the video inside the overlay window.</summary>
    private void MoveControls(bool floating)
    {
        EnsureOverlay();
        if (_overlay is null) return;

        if (floating && ReferenceEquals(Controls.Parent, RootGrid))
        {
            RootGrid.Children.Remove(Controls);
            Controls.VerticalAlignment = VerticalAlignment.Bottom;
            Controls.Background = FloatingBarBrush;
            Controls.BorderThickness = new Thickness(0);
            _overlay.Root.Children.Add(Controls);
        }
        else if (!floating && ReferenceEquals(Controls.Parent, _overlay.Root))
        {
            _overlay.Root.Children.Remove(Controls);
            Controls.VerticalAlignment = VerticalAlignment.Stretch;
            Controls.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            Controls.BorderThickness = new Thickness(0, 1, 0, 0);
            Controls.Visibility = Visibility.Visible;
            _overlay.Cursor = null;
            RootGrid.Children.Add(Controls); // still has Grid.Row = 2
        }
        QueueOverlayUpdate();
    }

    private void ShowChrome()
    {
        if (_overlay is null) return;
        _overlay.Cursor = null;
        Controls.Visibility = Visibility.Visible;
        _hideTimer.Stop();
        if (_isFullscreen) _hideTimer.Start();
    }

    /// <summary>Fullscreen only: hide the floating bar and the mouse pointer after a short idle.</summary>
    private void HideChrome()
    {
        _hideTimer.Stop();
        if (_overlay is null || !_isFullscreen) return;

        if (Flyout.IsOpen || Controls.IsMouseOver)
        {
            _hideTimer.Start(); // still in use, check again later
            return;
        }
        Controls.Visibility = Visibility.Hidden;
        _overlay.Cursor = Cursors.None;
    }

    // =====================================================================
    // Panel building helpers
    // =====================================================================

    private Brush Muted => (Brush)FindResource("MutedBrush");

    private void AddHeader(string text)
    {
        FlyoutBody.Children.Add(new TextBlock
        {
            Text = text.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = Muted,
            Margin = new Thickness(0, FlyoutBody.Children.Count == 0 ? 0 : 14, 0, 6),
        });
    }

    private void AddNote(string text)
    {
        FlyoutBody.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });
    }

    private void AddChoices<T>(IEnumerable<(string Label, T Value)> options, Func<T, bool> isSelected, Action<T> onSelect)
    {
        var wrap = new WrapPanel();
        string group = Guid.NewGuid().ToString("N");
        foreach (var (label, value) in options)
        {
            var chip = new RadioButton
            {
                Content = label,
                Style = (Style)FindResource("ChipStyle"),
                GroupName = group,
                IsChecked = isSelected(value),
                Focusable = false,
                Margin = new Thickness(0, 0, 6, 6),
            };
            chip.Checked += (_, _) => onSelect(value);
            wrap.Children.Add(chip);
        }
        FlyoutBody.Children.Add(wrap);
    }

    private void AddTrackChoices(List<MpvTrack> tracks, string property, MpvPlayer p)
    {
        var options = new List<(string, int)> { ("Off", -1) };
        options.AddRange(tracks.Select(t => (t.Label, t.Id)));
        bool anySelected = tracks.Any(t => t.Selected);
        AddChoices(options,
            id => id < 0 ? !anySelected : tracks.Any(t => t.Id == id && t.Selected),
            id => p.SetProperty(property, id < 0 ? "no" : id.ToString(CultureInfo.InvariantCulture)));
    }

    private void AddToggles(params (string Label, bool IsOn, Action<bool> OnChange)[] toggles)
    {
        var wrap = new WrapPanel();
        foreach (var (label, isOn, onChange) in toggles)
        {
            var chip = new CheckBox
            {
                Content = label,
                Style = (Style)FindResource("ChipStyle"),
                IsChecked = isOn,
                Focusable = false,
                Margin = new Thickness(0, 0, 6, 6),
            };
            chip.Checked += (_, _) => onChange(true);
            chip.Unchecked += (_, _) => onChange(false);
            wrap.Children.Add(chip);
        }
        FlyoutBody.Children.Add(wrap);
    }

    private void AddButtons(params (string Label, Action OnClick)[] buttons)
    {
        var wrap = new WrapPanel();
        foreach (var (label, onClick) in buttons)
        {
            var button = new Button { Content = label, Style = (Style)FindResource("PillButton") };
            button.Click += (_, _) => onClick();
            wrap.Children.Add(button);
        }
        FlyoutBody.Children.Add(wrap);
    }

    private void AddSlider(string label, double min, double max, double step, double value,
        Func<double, string> format, Action<double> onChange, double resetTo)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Style = (Style)FindResource("MediaSlider"),
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            SmallChange = step,
            LargeChange = step * 5,
            Value = Math.Clamp(value, min, max),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = new TextBlock
        {
            Text = format(slider.Value),
            FontSize = 12,
            Foreground = Muted,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var reset = new Button
        {
            Content = "",
            Style = (Style)FindResource("IconButton"),
            FontSize = 11,
            Height = 28,
            MinWidth = 28,
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "Reset",
        };

        slider.ValueChanged += (_, e) =>
        {
            text.Text = format(e.NewValue);
            onChange(e.NewValue);
        };
        reset.Click += (_, _) => slider.Value = resetTo;

        Grid.SetColumn(slider, 1);
        Grid.SetColumn(text, 2);
        Grid.SetColumn(reset, 3);
        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(text);
        grid.Children.Add(reset);
        FlyoutBody.Children.Add(grid);
    }

    private void AddInfo(string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var name = new TextBlock { Text = label, FontSize = 12, Foreground = Muted };
        var content = new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(content, 1);
        grid.Children.Add(name);
        grid.Children.Add(content);
        FlyoutBody.Children.Add(grid);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
