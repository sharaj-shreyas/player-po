using System.Windows.Media.Imaging;

namespace PlayerPo.Core.Mpv;

/// <summary>
/// Frame previews for the seek bar. Keeps one hidden, paused, silent mpv instance on the same file and,
/// on request, seeks it to a time and renders that frame in memory. Requests that arrive while a frame is
/// being made are collapsed: only the newest one is served, so dragging the pointer along the bar stays smooth.
/// </summary>
public sealed class FramePreviewer : IDisposable
{
    private readonly string _url;
    private readonly int _width;
    private readonly AutoResetEvent _signal = new(false);
    private readonly object _gate = new();
    private readonly Thread _thread;
    private double? _pending;
    private volatile bool _disposed;

    public FramePreviewer(string url, int width = 256)
    {
        _url = url;
        _width = width;
        _thread = new Thread(Run) { IsBackground = true, Name = "seek preview" };
        _thread.Start();
    }

    /// <summary>Raised on a background thread with the time and a frozen frame.</summary>
    public event Action<double, BitmapSource>? FrameReady;

    /// <summary>Ask for the frame at <paramref name="seconds"/>. Older pending requests are dropped.</summary>
    public void Request(double seconds)
    {
        lock (_gate) _pending = seconds;
        _signal.Set();
    }

    private void Run()
    {
        if (!MpvThumbnailer.CreateOffscreen(out IntPtr ctx, out IntPtr render, paused: true)) return;
        try
        {
            MpvThumbnailer.Command(ctx, "loadfile", _url);
            if (!MpvThumbnailer.WaitFor(ctx, MpvEventId.FileLoaded, 8000)) return;
            if (MpvThumbnailer.GetString(ctx, "vid") is null or "no") return; // audio only: nothing to show
            MpvThumbnailer.WaitFor(ctx, MpvEventId.PlaybackRestart, 2000);

            while (!_disposed)
            {
                _signal.WaitOne();
                if (_disposed) break;

                double? seconds;
                lock (_gate)
                {
                    seconds = _pending;
                    _pending = null;
                }
                if (seconds is not { } time) continue;

                MpvNative.mpv_render_context_update(render); // clear any stale "frame ready"
                MpvThumbnailer.Command(ctx, "seek",
                    time.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "absolute+keyframes");
                if (!MpvThumbnailer.WaitFor(ctx, MpvEventId.PlaybackRestart, 1500)) continue;
                if (!MpvThumbnailer.WaitForFrame(render, 800)) continue;

                if (MpvThumbnailer.RenderBitmap(ctx, render, _width) is { } frame)
                    FrameReady?.Invoke(time, frame);
            }
        }
        catch
        {
            // Preview is a nicety: on any problem it just stops.
        }
        finally
        {
            MpvNative.mpv_render_context_free(render);
            MpvNative.mpv_terminate_destroy(ctx);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _signal.Set();
        _thread.Join(2000);
        _signal.Dispose();
    }
}
