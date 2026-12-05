using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayerPo.Core.Mpv;

/// <summary>
/// Grabs one frame with a hidden, silent libmpv instance and returns it as JPEG bytes.
/// mpv renders straight into a byte array (software render API), so nothing is written to disk.
/// Works for videos, album art in audio files, and image formats WPF can't decode (WebP, HEIC...).
/// </summary>
public static unsafe class MpvThumbnailer
{
    private const ulong UpdateFrame = 1; // MPV_RENDER_UPDATE_FRAME

    /// <param name="url">A normal file path, or a protienpo:// url.</param>
    /// <param name="seekIntoVideo">Start 10% in, to skip black intros (videos only).</param>
    public static byte[]? TryCapture(string url, bool seekIntoVideo, int width = 480, int timeoutMs = 8000)
    {
        IntPtr ctx = IntPtr.Zero;
        IntPtr render = IntPtr.Zero;
        try
        {
            ctx = MpvNative.mpv_create();
            if (ctx == IntPtr.Zero) return null;

            Set(ctx, "config", "no");
            Set(ctx, "load-scripts", "no");
            Set(ctx, "ytdl", "no");
            Set(ctx, "terminal", "no");
            Set(ctx, "vo", "libmpv");
            Set(ctx, "ao", "null");
            Set(ctx, "aid", "no");
            Set(ctx, "sid", "no");
            Set(ctx, "hwdec", "no");
            Set(ctx, "hr-seek", "no");
            Set(ctx, "keep-open", "yes");
            Set(ctx, "sub-auto", "no");
            Set(ctx, "audio-display", "embedded-first");
            Set(ctx, "cache-on-disk", "no");
            if (seekIntoVideo) Set(ctx, "start", "10%");

            if (MpvNative.mpv_initialize(ctx) < 0) return null;
            ProtienpoProtocol.Register(ctx);

            // The render context must exist before the file loads (vo=libmpv needs it).
            IntPtr apiType = Marshal.StringToCoTaskMemUTF8("sw");
            try
            {
                MpvRenderParam* create = stackalloc MpvRenderParam[2];
                create[0] = new MpvRenderParam(MpvRenderParamType.ApiType, apiType);
                create[1] = default;
                if (MpvNative.mpv_render_context_create(out render, ctx, create) < 0) return null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(apiType);
            }

            Command(ctx, "loadfile", url);

            var clock = Stopwatch.StartNew();
            bool restarted = false;
            while (clock.ElapsedMilliseconds < timeoutMs)
            {
                var ev = (MpvEvent*)MpvNative.mpv_wait_event(ctx, 0.05);
                switch (ev->EventId)
                {
                    case MpvEventId.FileLoaded:
                        if (GetString(ctx, "vid") is null or "no") return null; // no picture (audio without art)
                        break;
                    case MpvEventId.EndFile:
                        var end = (MpvEventEndFile*)ev->Data;
                        if (end->Reason == 4) return null; // couldn't open
                        break;
                    case MpvEventId.PlaybackRestart:
                        restarted = true;
                        break;
                    case MpvEventId.Shutdown:
                        return null;
                }

                if (!restarted) continue;
                if ((MpvNative.mpv_render_context_update(render) & UpdateFrame) == 0) continue;

                byte[]? jpeg = RenderJpeg(ctx, render, width);
                if (jpeg is not null) return jpeg;
            }
            return null;
        }
        catch
        {
            return null; // missing libmpv, odd file... no thumbnail is fine
        }
        finally
        {
            if (render != IntPtr.Zero) MpvNative.mpv_render_context_free(render);
            if (ctx != IntPtr.Zero) MpvNative.mpv_terminate_destroy(ctx);
        }
    }

    private static byte[]? RenderJpeg(IntPtr ctx, IntPtr render, int maxWidth)
    {
        long displayWidth = GetLong(ctx, "dwidth"), displayHeight = GetLong(ctx, "dheight");
        if (displayWidth <= 0 || displayHeight <= 0) return null;

        int width = (int)Math.Min(maxWidth, displayWidth);
        int height = (int)Math.Clamp(Math.Round((double)width * displayHeight / displayWidth), 1, 1080);
        int stride = width * 4;
        var pixels = new byte[stride * height];

        int* size = stackalloc int[] { width, height };
        nuint strideValue = (nuint)stride;
        IntPtr format = Marshal.StringToCoTaskMemUTF8("bgr0");
        int result;
        try
        {
            fixed (byte* buffer = pixels)
            {
                MpvRenderParam* p = stackalloc MpvRenderParam[5];
                p[0] = new MpvRenderParam(MpvRenderParamType.SwSize, (IntPtr)size);
                p[1] = new MpvRenderParam(MpvRenderParamType.SwFormat, format);
                p[2] = new MpvRenderParam(MpvRenderParamType.SwStride, (IntPtr)(&strideValue));
                p[3] = new MpvRenderParam(MpvRenderParamType.SwPointer, (IntPtr)buffer);
                p[4] = default;
                result = MpvNative.mpv_render_context_render(render, p);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(format);
        }
        if (result < 0) return null;

        // bgr0 has the same memory layout as WPF's Bgr32.
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        bitmap.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static void Set(IntPtr ctx, string name, string value) => MpvNative.mpv_set_option_string(ctx, name, value);

    private static string? GetString(IntPtr ctx, string name)
    {
        IntPtr value = MpvNative.mpv_get_property_string(ctx, name);
        if (value == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(value); }
        finally { MpvNative.mpv_free(value); }
    }

    private static long GetLong(IntPtr ctx, string name) =>
        long.TryParse(GetString(ctx, name), out long v) ? v : 0;

    private static void Command(IntPtr ctx, params string[] args)
    {
        var pointers = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++) pointers[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            fixed (IntPtr* argv = pointers) MpvNative.mpv_command(ctx, (IntPtr)argv);
        }
        finally
        {
            foreach (IntPtr p in pointers)
                if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
    }
}
