using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// Nullable&lt;T&gt;(値が 4 / 8 バイト)の列を AVX2 の並べ替え(vpermd)で詰める・展開する。
/// ワイヤ形式はスカラー経路と同じ「存在ビットマップ + 存在する値だけ」で、LE 機専用。
/// </summary>
/// <remarks>
/// スカラーで詰めると「次の書き込み位置が前の要素の有無に依存する」直列の連鎖になり 1 要素 1 ns 前後かかるため、
/// 1 ベクトル(32 バイト)ぶんの要素をまとめて並べ替えて連鎖を要素数分の 1 にする。
/// </remarks>
internal static class NullableVector<T> where T : struct
{
    /// <summary>この経路を使えるときの値のサイズ(4 または 8)。使えなければ 0。</summary>
    public static readonly int ValueSize = Detect();

    private static readonly int Stride = Unsafe.SizeOf<T?>();
    private static readonly int ElementsPerVector = ValueSize == 0 ? 0 : 32 / Stride;

    /// <summary>HasValue を置く dword 位置のビット(vmovmskps の結果に対するマスク)。</summary>
    private static readonly uint HasLaneBits = ValueSize == 4 ? 0x55u : 0x11u;

    // 8 バイト値の書き込みは vmovmskps の値をそのまま添字にする。
    private static readonly Vector256<int>[] Compress = ValueSize == 8 ? BuildCompress() : Array.Empty<Vector256<int>>();
    private static readonly byte[] CompactBits = ValueSize == 8 ? BuildCompactBits() : Array.Empty<byte>();

    // 読み取り側は存在マスク(ElementsPerVector ビット)で引く
    private static readonly Vector256<int>[] Expand = ValueSize == 0 ? Array.Empty<Vector256<int>>() : BuildExpand();
    private static readonly Vector128<int> NullableFlags = Vector128.Create(0, 1, 0, 0);

    /// <summary>
    /// Nullable&lt;T&gt; の配置(先頭 1 バイトが HasValue、値が既定の位置)を実測で確かめる。想定と違えば 0 を返しスカラー経路を使わせる。
    /// </summary>
    private static int Detect()
    {
        if (!Avx2.IsSupported || !BitConverter.IsLittleEndian) return 0;
        int size = Unsafe.SizeOf<T>();
        if (size != 4 && size != 8) return 0;
        if (Unsafe.SizeOf<T?>() != size * 2) return 0;

        T? probe = default(T);
        ref byte start = ref Unsafe.As<T?, byte>(ref probe);
        if (start != 1) return 0;
        ref readonly T value = ref Nullable.GetValueRefOrDefaultRef(in probe);
        nint offset = Unsafe.ByteOffset(ref start, ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in value)));
        return offset == size ? size : 0;
    }

    private static int ValueLane(int element) => (element * Stride + ValueSize) / 4;
    private static int HasLane(int element) => element * Stride / 4;
    private static int DwordsPerValue => ValueSize / 4;

    /// <summary>vmovmskps の 8 ビット値 → 要素ごとの存在ビット(ElementsPerVector ビット)。</summary>
    private static int ToElementMask(int laneBits)
    {
        int mask = 0;
        for (int e = 0; e < ElementsPerVector; e++)
        {
            if ((laneBits & (1 << HasLane(e))) != 0) mask |= 1 << e;
        }
        return mask;
    }

    private static byte[] BuildCompactBits()
    {
        var table = new byte[256];
        for (int laneBits = 0; laneBits < 256; laneBits++)
        {
            uint mask = (uint)ToElementMask(laneBits);
            table[laneBits] = (byte)(mask | ((uint)BitOperations.PopCount(mask) << 4));
        }
        return table;
    }

    private static Vector256<int>[] BuildCompress()
    {
        var table = new Vector256<int>[256];
        Span<int> idx = stackalloc int[8];
        for (int laneBits = 0; laneBits < 256; laneBits++)
        {
            int mask = ToElementMask(laneBits);
            idx.Clear();
            int k = 0;
            for (int e = 0; e < ElementsPerVector; e++)
            {
                if ((mask & (1 << e)) == 0) continue;
                for (int d = 0; d < DwordsPerValue; d++) idx[k * DwordsPerValue + d] = ValueLane(e) + d;
                k++;
            }
            table[laneBits] = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(idx));
        }
        return table;
    }

    private static Vector256<int>[] BuildExpand()
    {
        var table = new Vector256<int>[1 << ElementsPerVector];
        Span<int> idx = stackalloc int[8];
        for (int mask = 0; mask < table.Length; mask++)
        {
            // 入力の下位 4 レーンには値、上位レーンの 4 と 5 には 0 と 1 を置く。
            idx.Fill(4);
            int k = 0;
            for (int e = 0; e < ElementsPerVector; e++)
            {
                if ((mask & (1 << e)) == 0) continue;
                idx[HasLane(e)] = 5;
                for (int d = 0; d < DwordsPerValue; d++) idx[ValueLane(e) + d] = k * DwordsPerValue + d;
                k++;
            }
            table[mask] = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(idx));
        }
        return table;
    }

    /// <summary>
    /// 1 ベクトル分の HasValue を、dword ごとのビット(vmovmskps の形)で返す。HasValue の位置以外のビットは 0。
    /// HasValue は各要素の先頭バイトで、その dword の下位 8 ビットだけを見る(詰め物のバイトは見ない)。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint PresenceLanes(Vector256<int> v)
        => ~Vector256.Equals(v & Vector256.Create(0xFF), Vector256<int>.Zero).ExtractMostSignificantBits() & HasLaneBits;

    /// <summary>
    /// 先頭 <paramref name="count"/> 要素を書き、値の領域に書いたバイト数を返す。値領域には全要素が存在する場合の容量を確保する。
    /// 端数(8 要素未満)は扱わず、処理した要素数を <paramref name="processed"/> に返す。
    /// </summary>
    public static int Write<TWriter>(ref T? source, int count, ref byte bitmap, ref byte values, out int processed)
        where TWriter : struct, IApexBufferWriter, allows ref struct
    {
        ref byte src = ref Unsafe.As<T?, byte>(ref source);
        if (ValueSize == 4)
        {
            return Write32<TWriter>(ref src, count, ref bitmap, ref values, out processed);
        }
        int vectorsPerByte = 8 / ElementsPerVector;
        int offset = 0;
        int i = 0;
        for (; i <= count - 8; i += 8)
        {
            uint presenceByte = 0;
            for (int v = 0; v < vectorsPerByte; v++)
            {
                var vector = Vector256.LoadUnsafe(ref src, (nuint)(i + v * ElementsPerVector) * (nuint)Stride).AsInt32();
                uint lanes = PresenceLanes(vector);
                uint code = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(CompactBits), lanes);
                presenceByte |= (code & 15) << (v * ElementsPerVector);
                var packed = Avx2.PermuteVar8x32(vector, Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Compress), lanes));
                packed.GetLower().AsByte().StoreUnsafe(ref Unsafe.Add(ref values, offset));
                offset += (int)(code >> 4) * ValueSize;
            }
            Unsafe.Add(ref bitmap, i >> 3) = (byte)presenceByte;
        }
        processed = i;
        return offset;
    }

    // 1回の呼び出しで配列全体を処理するため、読み書きのAVX2ループは初回から最適化する。
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Write32<TWriter>(ref byte source, int count, ref byte bitmap, ref byte values, out int processed)
        where TWriter : struct, IApexBufferWriter, allows ref struct
    {
        ref Vector256<int> indices = ref MemoryMarshal.GetArrayDataReference(Nullable32Tables.Compress32);
        ref byte wireBits = ref MemoryMarshal.GetArrayDataReference(Nullable32Tables.WireBits32);
        int blocks = count >> 3;
        int dense = WriteDensePrefix32(ref source, ref bitmap, ref values, blocks);
        ref byte src = ref Unsafe.Add(ref source, (nuint)dense * 64);
        ref byte bits = ref Unsafe.Add(ref bitmap, dense);
        ref byte packed = ref Unsafe.Add(ref values, dense * 32);
        for (int remaining = blocks - dense; remaining != 0; remaining--)
        {
            var low = Vector256.LoadUnsafe(ref src).AsSingle();
            var high = Vector256.LoadUnsafe(ref src, 32).AsSingle();
            var flags = Avx.Shuffle(low, high, 0x88);
            var zeroBytes = Avx2.CompareEqual(flags.AsByte(), Vector256<byte>.Zero);
            var absent = Avx2.ShiftLeftLogical(zeroBytes.AsUInt32(), 31);
            uint lanes = (uint)Avx.MoveMask(absent.AsSingle()) ^ 0xFFu;

            // 128 ビット内の shuffle が作る要素順は 0,1,4,5,2,3,6,7。
            // 表はその順の存在マスクからワイヤ順に詰めるレーンを選ぶ。
            var shuffled = Avx.Shuffle(low, high, 0xDD).AsInt32();
            var compressed = Avx2.PermuteVar8x32(shuffled, Unsafe.Add(ref indices, lanes));
            int packedBytes = BitOperations.PopCount(lanes) * sizeof(int);
            if (typeof(TWriter) == typeof(ApexSpanWriter))
            {
                // 呼び出し元の Span には、返却長を超える作業バイトを書かない。
                ref byte sourceBytes = ref Unsafe.As<Vector256<int>, byte>(ref compressed);
                Unsafe.CopyBlockUnaligned(ref packed, ref sourceBytes, (uint)packedBytes);
            }
            else
            {
                compressed.AsByte().StoreUnsafe(ref packed);
            }
            bits = Unsafe.Add(ref wireBits, lanes);
            packed = ref Unsafe.Add(ref packed, packedBytes);
            bits = ref Unsafe.Add(ref bits, 1);
            src = ref Unsafe.Add(ref src, 64);
        }
        processed = blocks * 8;
        return (int)Unsafe.ByteOffset(ref values, ref packed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteDensePrefix32(ref byte source, ref byte bitmap, ref byte values, int blocks)
    {
        ref byte input = ref source;
        ref byte bits = ref bitmap;
        ref byte output = ref values;
        int block = 0;
        for (; block < blocks; block++)
        {
            var low = Vector256.LoadUnsafe(ref input).AsSingle();
            var high = Vector256.LoadUnsafe(ref input, 32).AsSingle();
            var flags = Avx.Shuffle(low, high, 0x88);
            var zeroBytes = Avx2.CompareEqual(flags.AsByte(), Vector256<byte>.Zero);
            var absent = Avx2.ShiftLeftLogical(zeroBytes.AsUInt32(), 31);
            if (Avx.MoveMask(absent.AsSingle()) != 0) break;

            // 2 要素ずつ低・高に交互に入るので、そのペア順を元に戻す。
            var interleaved = Avx.Shuffle(low, high, 0xDD).AsInt64();
            Avx2.Permute4x64(interleaved, 0xD8).AsByte().StoreUnsafe(ref output);
            bits = 0xFF;
            input = ref Unsafe.Add(ref input, 64);
            bits = ref Unsafe.Add(ref bits, 1);
            output = ref Unsafe.Add(ref output, 32);
        }
        return block;
    }

    /// <summary>
    /// 先頭から 8 要素単位で展開する。1 グループ分の値 + 16 バイトが残っていない所で止め(範囲外を読まない)、処理した要素数と消費したバイト数を返す。
    /// </summary>
    public static int Read(ref T? destination, int count, ref byte bitmap, ref byte values, int valuesLength, out int processed)
    {
        ref byte dst = ref Unsafe.As<T?, byte>(ref destination);
        if (ValueSize == 4)
        {
            return Read32(ref dst, count, ref bitmap, ref values, valuesLength, out processed);
        }
        int vectorsPerByte = 8 / ElementsPerVector;
        int offset = 0;
        int i = 0;
        for (; i <= count - 8 && offset <= valuesLength - (8 * ValueSize + 16); i += 8)
        {
            uint presenceByte = Unsafe.Add(ref bitmap, i >> 3);
            for (int v = 0; v < vectorsPerByte; v++)
            {
                uint mask = (presenceByte >> (v * ElementsPerVector)) & ((1u << ElementsPerVector) - 1);
                var packed = Vector128.LoadUnsafe(ref Unsafe.Add(ref values, offset)).AsInt32();
                var expanded = Avx2.PermuteVar8x32(Vector256.Create(packed, NullableFlags),
                    Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Expand), mask));
                expanded.AsByte().StoreUnsafe(ref dst, (nuint)(i + v * ElementsPerVector) * (nuint)Stride);
                offset += BitOperations.PopCount(mask) * ValueSize;
            }
        }
        processed = i;
        return offset;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Read32(ref byte destination, int count, ref byte bitmap, ref byte values, int valuesLength, out int processed)
    {
        ref Vector256<int> indicesByByte = ref MemoryMarshal.GetArrayDataReference(Nullable32Tables.Expand32);
        ref Vector256<int> indicesByHalf = ref MemoryMarshal.GetArrayDataReference(Expand);
        ref byte packedLengths = ref MemoryMarshal.GetArrayDataReference(Nullable32Tables.PackedLengths32);
        var flags = Vector256.Create(0, 0, 0, 0, 0, 0, 0, 1);
        ref byte packed = ref values;
        ref byte presence = ref bitmap;
        ref byte output = ref destination;
        int blocks = count >> 3;
        int remaining = blocks;
        int consumed = 0;
        int batch = Math.Min(remaining, valuesLength >> 5);
        while (batch > 0)
        {
            // 1 ブロックの最大消費量・ロード幅はどちらも 32 バイト。
            for (int current = batch; current != 0; current--)
            {
                uint mask = presence;
                int packedLength = Unsafe.Add(ref packedLengths, mask);
                Vector256<int> lowResult;
                Vector256<int> highResult;
                if (packedLength <= 24)
                {
                    var input = Avx2.Blend(Vector256.LoadUnsafe(ref packed).AsInt32(), flags, 0xC0);
                    lowResult = Avx2.PermuteVar8x32(input, Unsafe.Add(ref indicesByByte, mask * 2));
                    highResult = Avx2.PermuteVar8x32(input, Unsafe.Add(ref indicesByByte, mask * 2 + 1));
                }
                else
                {
                    uint lowMask = mask & 0xF;
                    var low = Vector128.LoadUnsafe(ref packed).AsInt32();
                    var high = Vector128.LoadUnsafe(ref packed, Unsafe.Add(ref packedLengths, lowMask)).AsInt32();
                    lowResult = Avx2.PermuteVar8x32(Vector256.Create(low, NullableFlags), Unsafe.Add(ref indicesByHalf, lowMask));
                    highResult = Avx2.PermuteVar8x32(Vector256.Create(high, NullableFlags), Unsafe.Add(ref indicesByHalf, mask >> 4));
                }
                lowResult.AsByte().StoreUnsafe(ref output);
                highResult.AsByte().StoreUnsafe(ref output, 32);
                packed = ref Unsafe.Add(ref packed, packedLength);
                presence = ref Unsafe.Add(ref presence, 1);
                output = ref Unsafe.Add(ref output, 64);
            }

            remaining -= batch;
            consumed = (int)Unsafe.ByteOffset(ref values, ref packed);
            batch = Math.Min(remaining, (valuesLength - consumed) >> 5);
        }
        processed = (blocks - remaining) * 8;
        return consumed;
    }
}

// 並べ替えは値の型に依存しない。4 バイト型で同じ表を共有する。
internal static class Nullable32Tables
{
    internal static readonly byte[] WireBits32 = BuildWireBits32();
    internal static readonly Vector256<int>[] Compress32 = BuildCompress32();
    internal static readonly Vector256<int>[] Expand32 = BuildExpand32();
    internal static readonly byte[] PackedLengths32 = BuildPackedLengths32();

    private static byte[] BuildWireBits32()
    {
        var table = new byte[256];
        for (int mask = 0; mask < table.Length; mask++)
            table[mask] = (byte)((mask & 0xC3) | ((mask & 0x0C) << 2) | ((mask & 0x30) >> 2));
        return table;
    }

    private static Vector256<int>[] BuildCompress32()
    {
        ReadOnlySpan<byte> laneForElement = [0, 1, 4, 5, 2, 3, 6, 7];
        var table = new Vector256<int>[256];
        Span<int> indices = stackalloc int[8];
        for (int mask = 0; mask < table.Length; mask++)
        {
            indices.Clear();
            int packedIndex = 0;
            for (int element = 0; element < 8; element++)
            {
                int lane = laneForElement[element];
                if ((mask & (1 << lane)) != 0) indices[packedIndex++] = lane;
            }
            table[mask] = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(indices));
        }
        return table;
    }

    private static Vector256<int>[] BuildExpand32()
    {
        var table = new Vector256<int>[512];
        Span<int> indices = stackalloc int[8];
        for (int mask = 0; mask < 256; mask++)
        {
            if (BitOperations.PopCount((uint)mask) > 6) continue;
            int packedIndex = 0;
            for (int half = 0; half < 2; half++)
            {
                for (int lane = 0; lane < 4; lane++)
                {
                    bool present = (mask & (1 << (half * 4 + lane))) != 0;
                    indices[lane * 2] = present ? 7 : 6;
                    indices[lane * 2 + 1] = present ? packedIndex++ : 6;
                }
                table[mask * 2 + half] = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(indices));
            }
        }
        return table;
    }

    private static byte[] BuildPackedLengths32()
    {
        var lengths = new byte[256];
        for (uint mask = 0; mask < lengths.Length; mask++)
            lengths[mask] = (byte)(BitOperations.PopCount(mask) * 4);
        return lengths;
    }
}
