using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#if NET9_0_OR_GREATER
using System.Runtime.Intrinsics.X86;
#endif
using System.Text;

namespace ApexPack.Buffers;

/// <summary>
/// 文字列の符号化。
/// ヘッダーは <c>CompactUInt(((length &lt;&lt; 1) | wide) + 1)</c>、0 は null。
/// 全文字が U+00FF 以下なら 1 バイト/文字(Latin1)、それ以外は UTF-16LE。
/// </summary>
public static class StringCodec
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write<TWriter>(ref TWriter writer, string? value)
        where TWriter : struct, IPackBufferWriter, allows ref struct
    {
        if (value is null)
        {
            writer.GetSpanRef(1) = 0;
            return;
        }
#if NET9_0_OR_GREATER
        if (BitConverter.IsLittleEndian && (uint)(value.Length - 1) < 7 && TryWriteShortLatin1(ref writer, value))
            return;
#endif
        WriteChars(ref writer, value.AsSpan());
    }

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWriteShortLatin1<TWriter>(ref TWriter writer, string value)
        where TWriter : struct, IPackBufferWriter, allows ref struct
    {
        int length = value.Length;
        ref char source = ref MemoryMarshal.GetReference(value.AsSpan());
        if (length < 4)
        {
            uint c0 = source;
            uint c1 = length > 1 ? Unsafe.Add(ref source, 1) : 0u;
            uint c2 = length > 2 ? Unsafe.Add(ref source, 2) : 0u;
            if (((c0 | c1 | c2) & 0xFF00u) != 0)
                return false;

            ref byte dst = ref writer.Reserve(1 + length * 2);
            dst = (byte)(length * 2 + 1);
            Unsafe.Add(ref dst, 1) = (byte)c0;
            if (length > 1) Unsafe.Add(ref dst, 2) = (byte)c1;
            if (length > 2) Unsafe.Add(ref dst, 3) = (byte)c2;
            writer.Advance(1 + length);
            return true;
        }

        int tail = length - 4;
        ulong first = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref source));
        ulong last = tail == 0 ? first : Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref source, tail)));
        if (((first | last) & 0xFF00FF00FF00FF00UL) != 0)
            return false;

        // Keep WriteChars' capacity requirement for bounded and custom writers.
        ref byte head = ref writer.Reserve(1 + length * 2);
        head = (byte)(length * 2 + 1);
        ref byte body = ref Unsafe.Add(ref head, 1);
        Unsafe.WriteUnaligned(ref body, PackLatin1Word(first));
        if (tail != 0)
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref body, tail), PackLatin1Word(last));
        writer.Advance(1 + length);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint PackLatin1Word(ulong chars)
        => (uint)((chars & 0xFF) | ((chars >> 8) & 0xFF00) | ((chars >> 16) & 0xFF0000) | ((chars >> 24) & 0xFF000000));
#endif

    // Intentionally omit AggressiveOptimization (and NoInlining): keeping Tiered Compilation / Dynamic PGO
    // measured faster in A/B tests on StructLongText_Array1024 across .NET 9 (-5.4% with AO), .NET 10 (-14.0%), and .NET 11 (+12.2% without AO).
    public static void WriteChars<TWriter>(ref TWriter writer, ReadOnlySpan<char> chars)
        where TWriter : struct, IPackBufferWriter, allows ref struct
    {
        int length = chars.Length;
        if (length == 0)
        {
            writer.GetSpanRef(1) = 1;
            return;
        }

        bool le = TWriter.IsHostLittleEndian;
        uint narrowHeader = ((uint)length << 1) + 1;
        int narrowHeaderSize = Wire.CompactSize(narrowHeader);
        int wideHeaderSize = Wire.CompactSize(narrowHeader + 1);
        ref byte dest = ref writer.Reserve(wideHeaderSize + length * 2);

        if (narrowHeaderSize == wideHeaderSize)
        {
            // 縮小しながら非 Latin1 を検出する 1 パス。失敗したら UTF-16 で書き直す。
            if (TryNarrow(chars, ref Unsafe.Add(ref dest, narrowHeaderSize)))
            {
                Wire.WriteCompact(ref dest, narrowHeader, le);
                writer.Advance(narrowHeaderSize + length);
                return;
            }
        }
        else if (!chars.ContainsAnyExceptInRange('\0', 'ÿ'))
        {
            // ヘッダー長が縮小/非縮小で変わる境界の長さだけ事前判定する(長さ 32767 などまれな場合)
            TryNarrow(chars, ref Unsafe.Add(ref dest, narrowHeaderSize));
            Wire.WriteCompact(ref dest, narrowHeader, le);
            writer.Advance(narrowHeaderSize + length);
            return;
        }

        Wire.WriteCompact(ref dest, narrowHeader + 1, le);
        ref byte body = ref Unsafe.Add(ref dest, wideHeaderSize);
        var target = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref body), length);
        if (le)
        {
            chars.CopyTo(target);
        }
        else
        {
            EndianHelper.ReverseEndiannessChars(chars, target);
        }
        writer.Advance(wideHeaderSize + length * 2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? Read<TReader>(ref TReader reader)
        where TReader : struct, IPackBufferReader, allows ref struct
    {
#if NET9_0_OR_GREATER
        if (TReader.IsHostLittleEndian && typeof(TReader) == typeof(SpanReader)
            && Unsafe.As<TReader, SpanReader>(ref reader).TryReadLatin1Body(out var body))
        {
            return DecodeLatin1(body);
        }
#endif
        uint header = reader.ReadCompactUInt();
        if (header == 0) return null;
        if (header == 1) return string.Empty;
        return ReadBody(ref reader, header - 1);
    }

#if NET9_0_OR_GREATER
#if NET9_0
    [MethodImpl(MethodImplOptions.NoInlining)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    private static string DecodeLatin1(ReadOnlySpan<byte> source)
    {
        if (source.Length >= 32 && Avx2.IsSupported)
            return string.Create(source.Length, source, WidenLatin1);

        if (source.Length >= 16 && Vector128.IsHardwareAccelerated)
            return string.Create(source.Length, source, WidenLatin1Vector128);

        if (source.Length >= 8 && Vector128.IsHardwareAccelerated)
            return DecodeShortLatin1Vectorized(source);

        return string.Create(source.Length, source, static (destination, input) =>
        {
            ref byte src = ref MemoryMarshal.GetReference(input);
            ref char dst = ref MemoryMarshal.GetReference(destination);
            for (int i = 0; i < input.Length; i++)
            {
                Unsafe.Add(ref dst, i) = (char)Unsafe.Add(ref src, i);
            }
        });
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WidenLatin1Vector128(Span<char> destination, ReadOnlySpan<byte> input)
    {
        ref byte first = ref MemoryMarshal.GetReference(input);
        ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(destination));
        int last = input.Length - 16;
        int offset = 0;
        for (; offset <= last; offset += 16)
            Widen16Latin1Block(ref first, ref output, offset);
        if (offset != input.Length)
            Widen16Latin1Block(ref first, ref output, last);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WidenLatin1(Span<char> destination, ReadOnlySpan<byte> input)
    {
        ref byte first = ref MemoryMarshal.GetReference(input);
        ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(destination));
        int last = input.Length - Vector256<byte>.Count;
        int offset = 0;
        for (; offset <= last; offset += Vector256<byte>.Count)
            WidenLatin1Block(ref first, ref output, (nuint)offset);
        if (offset != input.Length)
            WidenLatin1Block(ref first, ref output, (nuint)last);
    }

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string DecodeShortLatin1Vectorized(ReadOnlySpan<byte> source)
    {
        return string.Create(source.Length, source, static (destination, input) =>
        {
            ref byte first = ref MemoryMarshal.GetReference(input);
            ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(destination));
            WidenShortLatin1Block(ref first, ref output, 0);
            int tail = input.Length - 8;
            if (tail != 0)
                WidenShortLatin1Block(ref first, ref output, tail);
        });
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Widen16Latin1Block(ref byte input, ref ushort output, int offset)
    {
        var bytes = Vector128.LoadUnsafe(ref input, (nuint)offset);
        var (lower, upper) = Vector128.Widen(bytes);
        lower.StoreUnsafe(ref output, (nuint)offset);
        upper.StoreUnsafe(ref output, (nuint)(offset + 8));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenShortLatin1Block(ref byte input, ref ushort output, int offset)
    {
        ulong eight = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref input, offset));
        var bytes = Vector128.CreateScalarUnsafe(eight).AsByte();
        Vector128.WidenLower(bytes).StoreUnsafe(ref output, (nuint)offset);
    }
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenLatin1Block(ref byte input, ref ushort output, nuint offset)
    {
        nuint upperOffset = offset + (nuint)Vector128<byte>.Count;
        var lower = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref input, offset)).AsUInt16();
        var upper = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref input, upperOffset)).AsUInt16();
        lower.StoreUnsafe(ref output, offset);
        upper.StoreUnsafe(ref output, upperOffset);
    }
#endif

#if NET9_0_OR_GREATER
    internal static void ReadPairs(ref SpanReader reader, scoped Span<(string?, string?)> destination)
    {
        var remaining = reader.RemainingSpan;
        int offset = 0;
        for (int i = 0; i < destination.Length; i++)
        {
            int pairStart = offset;
            if (TryTakeShortString(remaining, ref offset, out byte firstHeader, out var first)
                && TryTakeShortString(remaining, ref offset, out byte secondHeader, out var second))
            {
                destination[i] = (DecodeShortString(firstHeader, first), DecodeShortString(secondHeader, second));
                continue;
            }

            reader.Advance(pairStart);
            destination[i] = (Read(ref reader), Read(ref reader));
            remaining = reader.RemainingSpan;
            offset = 0;
        }
        reader.Advance(offset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryTakeShortString(ReadOnlySpan<byte> source, ref int offset, out byte header, out ReadOnlySpan<byte> body)
    {
        header = 0;
        body = default;
        if (offset == source.Length) return false;
        header = source[offset];
        if (header != 0 && (header > Wire.CompactOneByteMax || (header & 1) == 0)) return false;

        int length = header >> 1;
        if (length >= source.Length - offset) return false;
        body = source.Slice(offset + 1, length);
        offset += 1 + length;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? DecodeShortString(byte header, ReadOnlySpan<byte> body)
        => header == 0 ? null : DecodeLatin1(body);
#endif

    private static string ReadBody<TReader>(ref TReader reader, uint payload)
        where TReader : struct, IPackBufferReader, allows ref struct
    {
        uint length = payload >> 1;
        if ((payload & 1) == 0)
        {
            if (length > (uint)reader.Remaining) ThrowHelper.ThrowInvalidLength((int)Math.Min(length, int.MaxValue));
            ref readonly byte src = ref reader.GetSpanRef((int)length);
#if NET9_0_OR_GREATER
            if (TReader.IsHostLittleEndian && typeof(TReader) == typeof(SpanReader))
                return DecodeLatin1(MemoryMarshal.CreateReadOnlySpan(in src, (int)length));
#endif
            return Encoding.Latin1.GetString(MemoryMarshal.CreateReadOnlySpan(in src, (int)length));
        }

        if (length > (uint)(reader.Remaining >> 1)) ThrowHelper.ThrowInvalidLength((int)Math.Min(length, int.MaxValue));
        ref readonly byte wide = ref reader.GetSpanRef((int)length * 2);
        var chars = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<byte, char>(ref Unsafe.AsRef(in wide)), (int)length);
        if (TReader.IsHostLittleEndian)
        {
            return new string(chars);
        }
        return FillReversed(new string('\0', (int)length), chars);
    }

    /// <summary>
    /// 文字列と同じ形式を StringBuilder へ直接読む(中間の string を作らない。大きいと LOH の割り当てになるため)。
    /// </summary>
    public static System.Text.StringBuilder? ReadStringBuilder<TReader>(ref TReader reader)
        where TReader : struct, IPackBufferReader, allows ref struct
    {
        uint header = reader.ReadCompactUInt();
        if (header == 0) return null;
        if (header == 1) return new System.Text.StringBuilder();
        uint payload = header - 1;
        uint length = payload >> 1;
        Span<char> chunk = stackalloc char[1024];
        if ((payload & 1) == 0)
        {
            if (length > (uint)reader.Remaining) ThrowHelper.ThrowInvalidLength((int)Math.Min(length, int.MaxValue));
            var bytes = MemoryMarshal.CreateReadOnlySpan(in reader.GetSpanRef((int)length), (int)length);
            // 大きい入力では小さなチャンクを増やす。先頭に余りを含め、末尾の再確保を抑える。
            const int chunkCapacity = 8_000;
            int initialCapacity = length < 42_000 ? (int)length : chunkCapacity + (int)(length % chunkCapacity);
            var builder = new StringBuilder(initialCapacity);
            for (int offset = 0; offset < bytes.Length; offset += chunk.Length)
            {
                int n = Math.Min(chunk.Length, bytes.Length - offset);
                Encoding.Latin1.GetChars(bytes.Slice(offset, n), chunk);
                builder.Append(chunk.Slice(0, n));
            }
            // チャンクを増やした場合も、返す公開容量は従来どおりテキスト長にそろえる。
            if (builder.Capacity != (int)length) builder.Capacity = (int)length;
            return builder;
        }

        if (length > (uint)(reader.Remaining >> 1)) ThrowHelper.ThrowInvalidLength((int)Math.Min(length, int.MaxValue));
        ref readonly byte wide = ref reader.GetSpanRef((int)length * 2);
        var chars = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<byte, char>(ref Unsafe.AsRef(in wide)), (int)length);
        var result = new System.Text.StringBuilder((int)length);
        if (TReader.IsHostLittleEndian)
        {
            return result.Append(chars);
        }
        for (int offset = 0; offset < chars.Length; offset += chunk.Length)
        {
            int n = Math.Min(chunk.Length, chars.Length - offset);
            EndianHelper.ReverseEndiannessChars(chars.Slice(offset, n), chunk.Slice(0, n));
            result.Append(chunk.Slice(0, n));
        }
        return result;
    }

    private static string FillReversed(string target, ReadOnlySpan<char> source)
    {
        // 生成直後で未公開の文字列なので書き換えてよい
        var dest = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(target.AsSpan()), target.Length);
        EndianHelper.ReverseEndiannessChars(source, dest);
        return target;
    }

    /// <summary>
    /// UTF-16 を 1 バイト/文字へ縮小する。U+00FF を超える文字があれば false(出力は途中まで書かれている)。
    /// </summary>
#if NET9_0_OR_GREATER
    // Compile the narrowing loop early while leaving the UTF-16 fallback eligible for tiered PGO.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    private static bool TryNarrow(ReadOnlySpan<char> source, ref byte dest)
    {
        int length = source.Length;
        ref ushort src = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source));
        if (Vector128.IsHardwareAccelerated && (uint)(length - 8) < 8)
        {
            int tail = length - 8;
            var first = Vector128.LoadUnsafe(ref src);
            var last = Vector128.LoadUnsafe(ref src, (nuint)tail);
            var highMask = Vector128.Create((ushort)0xFF00);
            if (((first | last) & highMask) != Vector128<ushort>.Zero)
                return false;

            var packed = Vector128.Narrow(first, last).AsUInt64();
            Unsafe.WriteUnaligned(ref dest, packed.GetElement(0));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref dest, tail), packed.GetElement(1));
            return true;
        }
        int i = 0;

        if (Vector256.IsHardwareAccelerated && length >= 32)
        {
            var highMask = Vector256.Create((ushort)0xFF00);
            int last = length - 32;
            for (; i <= last; i += 32)
            {
                var a = Vector256.LoadUnsafe(ref src, (nuint)i);
                var b = Vector256.LoadUnsafe(ref src, (nuint)(i + 16));
                if (((a | b) & highMask) != Vector256<ushort>.Zero) return false;
                Vector256.Narrow(a, b).StoreUnsafe(ref dest, (nuint)i);
            }
            if (i < length)
            {
                var a = Vector256.LoadUnsafe(ref src, (nuint)last);
                var b = Vector256.LoadUnsafe(ref src, (nuint)(last + 16));
                if (((a | b) & highMask) != Vector256<ushort>.Zero) return false;
                Vector256.Narrow(a, b).StoreUnsafe(ref dest, (nuint)last);
            }
            return true;
        }

        if (Vector128.IsHardwareAccelerated)
        {
            var highMask = Vector128.Create((ushort)0xFF00);
            for (; i <= length - 16; i += 16)
            {
                var a = Vector128.LoadUnsafe(ref src, (nuint)i);
                var b = Vector128.LoadUnsafe(ref src, (nuint)(i + 8));
                if (((a | b) & highMask) != Vector128<ushort>.Zero) return false;
                Vector128.Narrow(a, b).StoreUnsafe(ref dest, (nuint)i);
            }
        }

        for (; i < length; i++)
        {
            ushort c = Unsafe.Add(ref src, i);
            if (c > 0xFF) return false;
            Unsafe.Add(ref dest, i) = (byte)c;
        }
        return true;
    }
}
