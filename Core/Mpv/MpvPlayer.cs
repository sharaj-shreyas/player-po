using System.Globalization;
using System.Runtime.InteropServices;

namespace PlayerPo.Core.Mpv;

/// <summary>
/// One libmpv instance drawing into a window handle. State (time, pause, volume...)
/// is kept up to date by a background event thread; the UI polls it.
/// </summary>
public sealed unsafe class MpvPlayer : IDisposable
{
    private IntPtr _ctx;
    private readonly Thread _eventThread;
    private volatile bool _disposed;

    public MpvPlayer(IntPtr windowHandle)
    {
        _ctx = MpvNative.mpv_create();
        if (_ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed.");

        // Embed into our window, ignore any mpv config on this PC, no OSC/keys of mpv's own.
        SetOption("wid", windowHandle.ToInt64().ToString(CultureInfo.InvariantCulture));
        SetOption("config", "no");
        SetOption("load-scripts", "no");
        SetOption("ytdl", "no");
        SetOption("terminal", "no");
        SetOption("osc", "no");
        SetOption("input-default-bindings", "no");
        SetOption("input-vo-keyboard", "no");
        SetOption("input-cursor", "no");
        SetOption("cursor-autohide", "no");
        SetOption("idle", "yes");
        SetOption("keep-open", "yes");        // stay on the last frame at the end
        SetOption("force-window", "yes");     // keep the surface for audio files too
        SetOption("audio-display", "embedded-first"); // show album art if the file has it
        SetOption("hwdec", "auto-safe");
        SetOption("cache-on-disk", "no");     // never spill to disk
        SetOption("save-position-on-quit", "no");

        int init = MpvNative.mpv_initialize(_ctx);
        if (init < 0)
        {
            MpvNative.mpv_terminate_destroy(_ctx);
            _ctx = IntPtr.Zero;
            throw new InvalidOperationException("mpv_initialize failed: " + MpvNative.ErrorString(init));
        }

        MpvNative.mpv_request_log_messages(_ctx, "warn");
        ProtienpoProtocol.Register(_ctx);

        MpvNative.mpv_observe_property(_ctx, 0, "time-pos", MpvFormat.Double);
        MpvNative.mpv_observe_property(_ctx, 0, "duration", MpvFormat.Double);
        MpvNative.mpv_observe_property(_ctx, 0, "pause", MpvFormat.Flag);
        MpvNative.mpv_observe_property(_ctx, 0, "volume", MpvFormat.Double);
        MpvNative.mpv_observe_property(_ctx, 0, "mute", MpvFormat.Flag);
        MpvNative.mpv_observe_property(_ctx, 0, "eof-reached", MpvFormat.Flag);
        MpvNative.mpv_observe_property(_ctx, 0, "speed", MpvFormat.Double);

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
        _eventThread.Start();
    }

    // ---------- State (written by the event thread) ----------

    public double TimePos { get; private set; }
    public double Duration { get; private set; }
    public bool Paused { get; private set; }
    public bool Muted { get; private set; }
    public bool EofReached { get; private set; }
    public double Volume { get; private set; } = 100;
    public double Speed { get; private set; } = 1;

    /// <summary>Raised on the event thread. Argument is an error message, or null for a normal end.</summary>
    public event Action<string?>? EndFile;
    public event Action? FileLoaded;
    public event Action<string>? Log;

    // ---------- Controls ----------

    public void Load(string url) => Command("loadfile", url, "replace");
    public void Stop() => Command("stop");
    public void TogglePause() => Command("cycle", "pause");
    public void SetPause(bool paused) => SetProperty("pause", paused ? "yes" : "no");
    public void SeekAbsolute(double seconds) => Command("seek", Num(Math.Max(0, seconds)), "absolute");
    public void SeekRelative(double seconds) => Command("seek", Num(seconds), "relative");
    public void SetVolume(double volume) => SetProperty("volume", Num(Math.Clamp(volume, 0, 130)));
    public void ToggleMute() => Command("cycle", "mute");
    public void SetSpeed(double speed) => SetProperty("speed", Num(Math.Clamp(speed, 0.25, 4)));

    public void Command(params string[] args)
    {
        if (_disposed) return;

        var pointers = new IntPtr[args.Length + 1]; // last entry stays NULL
        try
        {
            for (int i = 0; i < args.Length; i++)
                pointers[i] = Marshal.StringToCoTaskMemUTF8(args[i]);

            fixed (IntPtr* argv = pointers)
            {
                int result = MpvNative.mpv_command(_ctx, (IntPtr)argv);
                if (result < 0) Log?.Invoke($"{args[0]} failed: {MpvNative.ErrorString(result)}");
            }
        }
        finally
        {
            foreach (IntPtr p in pointers)
                if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
    }

    public void SetProperty(string name, string value)
    {
        if (_disposed) return;
        int result = MpvNative.mpv_set_property_string(_ctx, name, value);
        if (result < 0) Log?.Invoke($"set {name} failed: {MpvNative.ErrorString(result)}");
    }

    private void SetOption(string name, string value)
    {
        int result = MpvNative.mpv_set_option_string(_ctx, name, value);
        if (result < 0) System.Diagnostics.Debug.WriteLine($"mpv option {name}={value} ignored: {MpvNative.ErrorString(result)}");
    }

    private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // ---------- Events ----------

    private void EventLoop()
    {
        while (!_disposed)
        {
            var ev = (MpvEvent*)MpvNative.mpv_wait_event(_ctx, -1);
            if (_disposed) break;

            try
            {
                switch (ev->EventId)
                {
                    case MpvEventId.Shutdown:
                        return;
                    case MpvEventId.PropertyChange:
                        OnPropertyChange((MpvEventProperty*)ev->Data);
                        break;
                    case MpvEventId.FileLoaded:
                        EofReached = false;
                        FileLoaded?.Invoke();
                        break;
                    case MpvEventId.EndFile:
                        var end = (MpvEventEndFile*)ev->Data;
                        if (end->Reason == 4) EndFile?.Invoke(MpvNative.ErrorString(end->Error));
                        else if (end->Reason == 0) EndFile?.Invoke(null);
                        break;
                    case MpvEventId.LogMessage:
                        var log = (MpvEventLogMessage*)ev->Data;
                        string prefix = Marshal.PtrToStringUTF8(log->Prefix) ?? "";
                        string text = Marshal.PtrToStringUTF8(log->Text) ?? "";
                        Log?.Invoke($"[{prefix}] {text}".TrimEnd());
                        break;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"mpv event handler failed: {ex}");
            }
        }
    }

    private void OnPropertyChange(MpvEventProperty* prop)
    {
        string name = Marshal.PtrToStringUTF8(prop->Name) ?? "";
        bool hasValue = prop->Data != IntPtr.Zero && prop->Format != MpvFormat.None;

        switch (name)
        {
            case "time-pos": TimePos = hasValue ? *(double*)prop->Data : 0; break;
            case "duration": Duration = hasValue ? *(double*)prop->Data : 0; break;
            case "volume": if (hasValue) Volume = *(double*)prop->Data; break;
            case "speed": if (hasValue) Speed = *(double*)prop->Data; break;
            case "pause": Paused = hasValue && *(int*)prop->Data != 0; break;
            case "mute": Muted = hasValue && *(int*)prop->Data != 0; break;
            case "eof-reached": EofReached = hasValue && *(int*)prop->Data != 0; break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MpvNative.mpv_wakeup(_ctx);
        _eventThread.Join(1000);
        MpvNative.mpv_terminate_destroy(_ctx);
        _ctx = IntPtr.Zero;
    }
}
