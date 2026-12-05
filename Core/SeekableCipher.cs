using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace PlayerPo.Core;

/// <summary>
/// Seekable XOR scrambler. The keystream for any byte position is computed directly
/// from (key, position / 8), so any range can be un-scrambled without touching the
/// bytes before it. Applying Transform twice restores the original data.
/// This hides content from casual browsing; it is not meant as strong encryption.
/// </summary>
public static class SeekableCipher
{
    // Each section gets its own key so the title, thumbnail and payload keystreams never overlap.
    public static ulong TitleKey(ulong seed) => Mix(seed ^ 0x0000_0054_4954_4C45UL);     // "TITLE"
    public static ulong ThumbnailKey(ulong seed) => Mix(seed ^ 0x0000_0054_4855_4D42UL); // "THUMB"
    public static ulong PayloadKey(ulong seed) => Mix(seed ^ 0x0000_0050_4159_4C44UL);   // "PAYLD"

    /// <summary>Scrambles or un-scrambles <paramref name="data"/>, which starts at <paramref name="position"/> within its section.</summary>
    public static void Transform(ulong key, long position, Span<byte> data)
    {
        if (data.IsEmpty) return;
        ArgumentOutOfRangeException.ThrowIfNegative(position);

        ulong block = (ulong)position >> 3;
        int lane = (int)(position & 7);
        int i = 0;

        // Unaligned head
        if (lane != 0)
        {
            ulong ks = Block(key, block++);
            while (lane < 8 && i < data.Length)
            {
                data[i++] ^= (byte)(ks >> (lane * 8));
                lane++;
            }
        }

        // Aligned 8-byte blocks
        while (data.Length - i >= 8)
        {
            Span<byte> chunk = data.Slice(i, 8);
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(chunk) ^ Block(key, block++);
            BinaryPrimitives.WriteUInt64LittleEndian(chunk, value);
            i += 8;
        }

        // Tail
        if (i < data.Length)
        {
            ulong ks = Block(key, block);
            for (int tailLane = 0; i < data.Length; tailLane++)
            {
                data[i++] ^= (byte)(ks >> (tailLane * 8));
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Block(ulong key, ulong index) => Mix(key ^ (index * 0xD6E8_FEB8_6659_FD93UL));

    // SplitMix64 finalizer
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong z)
    {
        z += 0x9E37_79B9_7F4A_7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
        return z ^ (z >> 31);
    }
}
