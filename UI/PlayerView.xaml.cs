using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PlayerPo.Core;
using PlayerPo.Core.Mpv;

namespace PlayerPo.UI;

public partial class PlayerView : UserControl
{
    private static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2 };

    private readonly DispatcherTimer _timer;
    private MpvPlayer? _player;
    private bool _dragging;
    private bool _updating;
    private bool _isFullscreen;

    public PlayerView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshUi();
    }

    public event EventHandler? CloseRequested;
    public event EventHandler? FullscreenToggleRequested;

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

    // ---------- Lifecycle ----------

    public async Task OpenAsync(ProtienpoFile file)
    {
        TitleText.Text = file.Title;
        MessageText.Text = "";
        Visibility = Visibility.Visible;

        // Let layout run so the video window exists before mpv attaches to it.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

        if (!EnsurePlayer()) return;
        _player!.Load(ProtienpoProtocol.UrlFor(file));
        _player.SetPause(false);
        _timer.Start();
    }

    /// <summary>Stops playback and releases the file, keeps mpv alive for the next open.</summary>
    public void Stop()
    {
        _timer.Stop();
        _player?.Stop();
    }

    /// <summary>Call when the app closes.</summary>
    public void Shutdown()
    {
        _timer.Stop();
        _player?.Dispose();
        _player = null;
    }

    private bool EnsurePlayer()
    {
        if (_player is not null) return true;

        if (Video.VideoHandle == IntPtr.Zero)
        {
            MessageText.Text = "Video surface isn't ready, try again.";
            return false;
        }

        try
        {
            _player = new MpvPlayer(Video.VideoHandle);
            _player.EndFile += error => Dispatcher.InvokeAsync(() =>
            {
                if (error is not null) MessageText.Text = $"Couldn't play this file: {error}";
            });
            _player.Log += message => System.Diagnostics.Debug.WriteLine("mpv " + message);
            return true;
        }
        catch (DllNotFoundException)
        {
            MessageText.Text = "libmpv-2.dll not found. Put it in the native folder and rebuild.";
        }
        catch (BadImageFormatException)
        {
            MessageText.Text = "libmpv-2.dll is not the 64-bit (x86_64) build.";
        }
        catch (Exception ex)
        {
            MessageText.Text = "Couldn't start the player: " + ex.Message;
        }
        return false;
    }

    // ---------- UI refresh (polls player state 5x a second) ----------

    private void RefreshUi()
    {
        if (_player is null) return;

        double duration = _player.Duration;
        double position = _player.TimePos;

        _updating = true;
        SeekSlider.Maximum = duration > 0 ? duration : 1;
        if (!_dragging) SeekSlider.Value = Math.Clamp(position, 0, SeekSlider.Maximum);
        if (!VolumeSlider.IsMouseCaptureWithin) VolumeSlider.Value = Math.Min(_player.Volume, 100);
        _updating = false;

        if (!_dragging) PositionText.Text = FormatTime(position);
        DurationText.Text = FormatTime(duration);
        PlayPauseButton.Content = _player.Paused || _player.EofReached ? "" : "";
        MuteButton.Content = _player.Muted || _player.Volume <= 0 ? "" : "";
        SpeedButton.Content = $"{_player.Speed:0.##}x";
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ---------- Actions ----------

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

    private void ChangeVolume(double delta)
    {
        if (_player is null) return;
        _player.SetVolume(Math.Clamp(_player.Volume + delta, 0, 100));
    }

    /// <summary>Keyboard shortcuts, routed from the main window. Returns true if handled.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Space: TogglePlay(); return true;
            case Key.Left: _player?.SeekRelative(-5); return true;
            case Key.Right: _player?.SeekRelative(5); return true;
            case Key.Up: ChangeVolume(5); return true;
            case Key.Down: ChangeVolume(-5); return true;
            case Key.M: _player?.ToggleMute(); return true;
            case Key.F: FullscreenToggleRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Escape:
                if (IsFullscreen) FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlay();
    private void Back10_Click(object sender, RoutedEventArgs e) => _player?.SeekRelative(-10);
    private void Forward10_Click(object sender, RoutedEventArgs e) => _player?.SeekRelative(10);
    private void Mute_Click(object sender, RoutedEventArgs e) => _player?.ToggleMute();
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (_player is null) return;
        double current = _player.Speed;
        double next = Speeds.FirstOrDefault(s => s > current + 0.01, Speeds[0]);
        _player.SetSpeed(next);
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        PositionText.Text = FormatTime(e.NewValue);
        if (!_dragging) _player?.SeekAbsolute(e.NewValue); // click on the bar
    }

    private void Seek_DragStarted(object sender, DragStartedEventArgs e) => _dragging = true;

    private void Seek_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _dragging = false;
        _player?.SeekAbsolute(SeekSlider.Value);
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        _player?.SetVolume(e.NewValue);
    }
}
