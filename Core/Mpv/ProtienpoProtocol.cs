using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PlayerPo.Core.Mpv;

/// <summary>
/// Registers protienpo:// with libmpv. mpv calls these callbacks on its own thread
/// whenever it needs bytes: we read just that range from disk and un-scramble it in RAM.
/// URL form: protienpo://7f3a9c2e1b04  (the vault file name without extension).
/// </summary>
internal static unsafe class ProtienpoProtocol
{
    public const string Scheme = "protienpo";
    private const string Prefix = Scheme + "://";

    /// <summary>Vault folder that protienpo:// names are resolved in.</summary>
    public static string? VaultRoot { get; set; }

    public static string UrlFor(ProtienpoFile file) =>
        Prefix + Path.GetFileNameWithoutExtension(file.FilePath);

    public static void Register(IntPtr ctx)
    {
        var open = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)&Open;
        int result = MpvNative.mpv_stream_cb_add_ro(ctx, Scheme, IntPtr.Zero, open);
        if (result < 0)
            throw new InvalidOperationException("Couldn't register protienpo:// with libmpv: " + MpvNative.ErrorString(result));
    }

    private static string? Resolve(string uri)
    {
        if (!uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || VaultRoot is null) return null;

        string name = uri[Prefix.Length..].TrimEnd('/');
        // Only plain hex names: nothing like ..\ can reach outside the vault.
        if (name.Length is 0 or > 64 || !name.All(Uri.IsHexDigit)) return null;

        string path = Path.Combine(VaultRoot, name + ProtienpoFormat.Extension);
        return File.Exists(path) ? path : null;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Open(IntPtr userData, IntPtr uriPtr, IntPtr infoPtr)
    {
        try
        {
            string? path = Resolve(Marshal.PtrToStringUTF8(uriPtr) ?? "");
            if (path is null) return MpvNative.ErrorLoadingFailed;

            Stream stream = ProtienpoFile.Open(path).OpenPayload();
            GCHandle handle = GCHandle.Alloc(stream);

            var info = (MpvStreamCbInfo*)infoPtr;
            info->Cookie = GCHandle.ToIntPtr(handle);
            info->ReadFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong, long>)&Read;
            info->SeekFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, long, long>)&Seek;
            info->SizeFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, long>)&Size;
            info->CloseFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Close;
            return 0;
        }
        catch
        {
            return MpvNative.ErrorLoadingFailed;
        }
    }

    private static Stream StreamFor(IntPtr cookie) => (Stream)GCHandle.FromIntPtr(cookie).Target!;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static long Read(IntPtr cookie, IntPtr buffer, ulong count)
    {
        try
        {
            int n = (int)Math.Min(count, int.MaxValue);
            return StreamFor(cookie).Read(new Span<byte>((void*)buffer, n));
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static long Seek(IntPtr cookie, long offset)
    {
        try
        {
            return StreamFor(cookie).Seek(offset, SeekOrigin.Begin);
        }
        catch
        {
            return MpvNative.ErrorGeneric;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static long Size(IntPtr cookie)
    {
        try
        {
            return StreamFor(cookie).Length;
        }
        catch
        {
            return MpvNative.ErrorUnsupported;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Close(IntPtr cookie)
    {
        try
        {
            GCHandle handle = GCHandle.FromIntPtr(cookie);
            (handle.Target as Stream)?.Dispose();
            handle.Free();
        }
        catch
        {
            // nothing useful to do here
        }
    }
}
