using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// 連続領域の要素列の読み書き。固定長要素は領域確保 1 回で済ませ、LE 機かつメモリ表現が正規形なら一括コピーする。
/// </summary>
public static class Sequence
{
    /// <summary>件数ヘッダー(count + 1)と要素を書く。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteSpan<TWriter, TTracker, T, TFormatter>(ref TWriter writer, scoped ReadOnlySpan<T> span, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        if (TFormatter.FixedSize >= 0)
        {
            WriteFixedSpan<TWriter, T, TFormatter>(ref writer, span);
            return;
        }

        writer.WriteCollectionHeader(span.Length);
        if (TryWriteBulkElements<TWriter, TTracker, T, TFormatter>(ref writer, span, span.Length))
        {
            return;
        }
        for (int i = 0; i < span.Length; i++)
        {
            TFormatter.Write(ref writer, in span[i], ref tracker);
        }
    }

    /// <summary>件数ヘッダーなしで要素だけを書く(件数を別に書いた場合)。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteElements<TWriter, TTracker, T, TFormatter>(ref TWriter writer, scoped ReadOnlySpan<T> span, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int size = TFormatter.FixedSize;
        if (size >= 0)
        {
            int body = checked(span.Length * size);
            ref byte dst = ref writer.GetSpanRef(body);
            CopyFixedOut<T, TFormatter>(ref dst, span, TWriter.IsHostLittleEndian);
            return;
        }
        if (TryWriteBulkElements<TWriter, TTracker, T, TFormatter>(ref writer, span, span.Length))
        {
            return;
        }
        for (int i = 0; i < span.Length; i++)
        {
            TFormatter.Write(ref writer, in span[i], ref tracker);
        }
    }

    /// <summary>
    /// 複数セグメントの列を、1 本の配列へ写さずに書く。バイト列は、つなげた配列を <see cref="WriteSpan"/> で書いた場合と同じ。
    /// 要素は 1 つずつ独立した形式なので(存在ビットマップを先に書くのは T?[] と List&lt;T?&gt; だけ)、セグメントの境界で分けてよい。
    /// </summary>
    internal static void WriteSequence<TWriter, TTracker, T, TFormatter>(ref TWriter writer, scoped in ReadOnlySequence<T> value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        if (!TryGetSegmentedCount(in value, out int count))
        {
            // 配列にできない件数や、RunningIndex と中身が食い違う列は、ToArray の例外と結果をそのまま使う
            WriteSpan<TWriter, TTracker, T, TFormatter>(ref writer, value.ToArray(), ref tracker);
            return;
        }

        int remaining = count;
        int size = TFormatter.FixedSize;
        if (size >= 0)
        {
            // WriteFixedSpan と同じく、領域の確保は全体で 1 回
            bool le = TWriter.IsHostLittleEndian;
            int body = checked(count * size);
            int headerSize = Wire.CompactSize((uint)count + 1);
            ref byte p = ref writer.GetSpanRef(checked(headerSize + body));
            Wire.WriteCompact(ref p, (uint)count + 1, le);
            p = ref Unsafe.Add(ref p, headerSize);
            foreach (ReadOnlyMemory<T> segment in value)
            {
                ReadOnlySpan<T> span = segment.Span;
                // 数えた後に列が変わっても、確保した領域の外へは書かない
                if (span.Length > remaining) ThrowCollectionModified();
                CopyFixedOut<T, TFormatter>(ref p, span, le);
                p = ref Unsafe.Add(ref p, span.Length * size);
                remaining -= span.Length;
            }
        }
        else
        {
            writer.WriteCollectionHeader(count);
            foreach (ReadOnlyMemory<T> segment in value)
            {
                ReadOnlySpan<T> span = segment.Span;
                if (span.Length > remaining) ThrowCollectionModified();
                remaining -= span.Length;
                if (span.IsEmpty || TryWriteBulkElements<TWriter, TTracker, T, TFormatter>(ref writer, span, count)) continue;
                for (int i = 0; i < span.Length; i++)
                {
                    TFormatter.Write(ref writer, in span[i], ref tracker);
                }
            }
        }
        if (remaining != 0) ThrowCollectionModified();
    }

    /// <summary>件数が配列に収まり、各セグメントの長さの合計とも一致するなら true。</summary>
    private static bool TryGetSegmentedCount<T>(scoped in ReadOnlySequence<T> value, out int count)
    {
        count = 0;
        long length = value.Length;
        if ((ulong)length > (ulong)Array.MaxLength) return false;
        long total = 0;
        foreach (ReadOnlyMemory<T> segment in value) total += segment.Length;
        count = (int)length;
        return total == length;
    }

    /// <param name="writer">書き込み先。</param>
    /// <param name="span">書く要素。</param>
    /// <param name="count">列全体の件数。セグメントに分かれていても、全体が 1 本の場合と同じ経路を選ぶために使う。</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryWriteBulkElements<TWriter, TTracker, T, TFormatter>(ref TWriter writer, scoped ReadOnlySpan<T> span, int count)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        if (!typeof(T).IsValueType && typeof(TTracker) == typeof(NullReferenceTracker)
            && TFormatter.ReadsLikeRoot && count > 1)
        {
            if (typeof(TWriter) == typeof(BufferWriter))
            {
                return FormatterCache<T>.Instance.TryWriteElements(ref Unsafe.As<TWriter, BufferWriter>(ref writer), span);
            }
            if (typeof(TWriter) == typeof(SpanWriter))
            {
                return FormatterCache<T>.Instance.TryWriteElements(ref Unsafe.As<TWriter, SpanWriter>(ref writer), span);
            }
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteFixedSpan<TWriter, T, TFormatter>(ref TWriter writer, scoped ReadOnlySpan<T> span)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TFormatter : IFormatter<T>
    {
        bool le = TWriter.IsHostLittleEndian;
        int count = span.Length;
        int body = checked(count * TFormatter.FixedSize);
        // ヘッダーの長さは件数から決まるので、ちょうどの大きさを確保する(正確なサイズの配列へ直接書く経路でも足りるように)
        int headerSize = Wire.CompactSize((uint)count + 1);
        ref byte p = ref writer.GetSpanRef(checked(headerSize + body));
        Wire.WriteCompact(ref p, (uint)count + 1, le);
        CopyFixedOut<T, TFormatter>(ref Unsafe.Add(ref p, headerSize), span, le);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyFixedOut<T, TFormatter>(ref byte dst, scoped ReadOnlySpan<T> span, bool le)
        where TFormatter : IFormatter<T>
    {
        int size = TFormatter.FixedSize;
        if (le && TFormatter.IsRawLayout)
        {
            if (span.Length > 0)
            {
                Unsafe.CopyBlockUnaligned(ref dst, ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(span)), (uint)(span.Length * size));
            }
            return;
        }
        if (le && size > 0 && TFormatter.RawPrefixSize == size)
        {
            // メモリの先頭はワイヤと同じで、後ろに詰め物がある型(例: (int, int, int))。詰め物を飛ばしてまとめて写す
            Wire.PackStrided(ref dst, ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(span)), span.Length, Unsafe.SizeOf<T>(), size);
            return;
        }
        for (int i = 0; i < span.Length; i++)
        {
            TFormatter.WriteFixed(ref Unsafe.Add(ref dst, i * size), in span[i], le);
        }
    }

    /// <summary>件数が分かった後で要素を <paramref name="destination"/> に読む。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, scoped Span<T> destination, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int size = TFormatter.FixedSize;
        if (size >= 0)
        {
            int body = checked(destination.Length * size);
            ref readonly byte src = ref reader.GetSpanRef(body);
            bool le = TReader.IsHostLittleEndian;
            if (le && TFormatter.IsRawLayout)
            {
                if (body > 0)
                {
                    Unsafe.CopyBlockUnaligned(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(destination)), ref Unsafe.AsRef(in src), (uint)body);
                }
                return;
            }
            if (le && size > 0 && TFormatter.RawPrefixSize == size)
            {
                Wire.UnpackStrided(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(destination)), ref Unsafe.AsRef(in src), destination.Length, Unsafe.SizeOf<T>(), size);
                return;
            }
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = TFormatter.ReadFixed(in Unsafe.Add(ref Unsafe.AsRef(in src), i * size), le);
            }
            return;
        }

#if NET9_0_OR_GREATER
        if (typeof(TReader) == typeof(SpanReader) && typeof(TTracker) == typeof(NullReferenceTracker)
            && typeof(TGuard) == typeof(TrustedSecurityGuard)
            && typeof(TFormatter) == typeof(ValueTupleFormatter<string?, string?, StringFormatter, StringFormatter>))
        {
            ref var first = ref Unsafe.As<T, (string?, string?)>(ref MemoryMarshal.GetReference(destination));
            StringCodec.ReadPairs(ref Unsafe.As<TReader, SpanReader>(ref reader), MemoryMarshal.CreateSpan(ref first, destination.Length));
            return;
        }
#endif

        // 参照型の要素は共有ジェネリックコードになり、要素ごとの呼び出しに実行時の検索が入る。
        // よく使う組み合わせ(SpanReader・追跡なし・信頼済み)では、型を具体的に書いた生成コードにまとめて読ませる
        if (!typeof(T).IsValueType && typeof(TReader) == typeof(SpanReader) && typeof(TTracker) == typeof(NullReferenceTracker)
            && typeof(TGuard) == typeof(TrustedSecurityGuard) && TFormatter.ReadsLikeRoot && destination.Length > 1)
        {
            if (FormatterCache<T>.Instance.TryReadElements(ref Unsafe.As<TReader, SpanReader>(ref reader), destination))
                return;
        }

        for (int i = 0; i < destination.Length; i++)
        {
            destination[i] = TFormatter.Read(ref reader, ref tracker, ref guard);
        }
    }

    /// <summary>件数ヘッダーを読む(null は -1)。要素の最小サイズで割り当て爆弾を事前に拒否する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadCount<TReader, TGuard, T, TFormatter>(ref TReader reader, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
        => reader.ReadCollectionHeader(ref guard, TFormatter.MinWireSize);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[] AllocateArray<T, TFormatter>(int count)
        where TFormatter : IFormatter<T>
    {
        if (count == 0) return Array.Empty<T>();
        return TFormatter.FixedSize >= 0 && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            ? GC.AllocateUninitializedArray<T>(count)
            : new T[count];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[]? ReadArray<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
#if NET10_0
        if (typeof(TReader) == typeof(SpanReader) && typeof(TGuard) == typeof(TrustedSecurityGuard)
            && TReader.IsHostLittleEndian && Unsafe.SizeOf<T>() == 128 && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && TFormatter.FixedSize == 128 && TFormatter.IsRawLayout && (uint)TFormatter.MinWireSize <= 128
            && Unsafe.As<TReader, SpanReader>(ref reader).TryReadFixedBody(33, 4096, out var block))
        {
            var result = GC.AllocateUninitializedArray<T>(32);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(block), 4096);
            return result;
        }
#endif
#if NET9_0_OR_GREATER
        if (typeof(TReader) == typeof(SpanReader) && typeof(TGuard) == typeof(TrustedSecurityGuard)
            && TReader.IsHostLittleEndian && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && TFormatter.IsRawLayout && TFormatter.FixedSize == Unsafe.SizeOf<T>()
            && TFormatter.MinWireSize == TFormatter.FixedSize
            && Unsafe.As<TReader, SpanReader>(ref reader).TryReadShortOrMediumCollectionBody(Unsafe.SizeOf<T>(), out int rawCount, out var rawBody))
        {
            if (rawCount == 1)
#if NET11_0_OR_GREATER
                return ReadRawSingle<T>(in MemoryMarshal.GetReference(rawBody));
#else
                return [Unsafe.ReadUnaligned<T>(in MemoryMarshal.GetReference(rawBody))];
#endif
            var rawResult = GC.AllocateUninitializedArray<T>(rawCount);
            ref byte rawDst = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(rawResult));
            if (rawBody.Length >= 4096)
                rawBody.CopyTo(MemoryMarshal.CreateSpan(ref rawDst, rawBody.Length));
            else
                Unsafe.CopyBlockUnaligned(ref rawDst, ref MemoryMarshal.GetReference(rawBody), (uint)rawBody.Length);
            return rawResult;
        }
#endif
        int count = ReadCount<TReader, TGuard, T, TFormatter>(ref reader, ref guard);
        if (count < 0) return null;
        if (count != 0 && TReader.IsHostLittleEndian && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && TFormatter.IsRawLayout && TFormatter.FixedSize == Unsafe.SizeOf<T>())
        {
            int bytes = checked(count * Unsafe.SizeOf<T>());
            ref readonly byte source = ref reader.GetSpanRef(bytes);
#if NET10_0
            if (Unsafe.SizeOf<T>() == 128)
            {
                if (count == 1)
                {
                    var single = new T[1];
                    Unsafe.CopyBlockUnaligned(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(single)), ref Unsafe.AsRef(in source), 128);
                    return single;
                }
                if (bytes >= 64 * 1024)
                    return CopyLargeArray<T>(in source, count, bytes);
            }
#endif
            if (count == 1)
#if NET11_0_OR_GREATER
                return ReadRawSingle<T>(in source);
#else
                return [Unsafe.ReadUnaligned<T>(in source)];
#endif
#if NET10_0_OR_GREATER
            if (bytes >= 64 * 1024)
                return CopyLargeArray<T>(in source, count, bytes);
#endif
            // The compact header can leave the input unaligned. Copy bytes to aligned managed storage.
            var result = GC.AllocateUninitializedArray<T>(count);
            Unsafe.CopyBlockUnaligned(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result)),
                ref Unsafe.AsRef(in source), (uint)bytes);
            return result;
        }
        if (count == 1 && !typeof(T).IsValueType && TFormatter.FixedSize < 0)
        {
            var single = new T[1];
            // ここで確保した正確な型の配列へ書くため、共変配列の型チェックは不要。
            MemoryMarshal.GetArrayDataReference(single) = TFormatter.Read(ref reader, ref tracker, ref guard);
            return single;
        }
        var array = AllocateArray<T, TFormatter>(count);
        ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, array, ref tracker, ref guard);
        return array;
    }

#if NET11_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T[] ReadRawSingle<T>(ref readonly byte source)
    {
        int size = Unsafe.SizeOf<T>();
        if (size is 16 or 128)
        {
            var result = new T[1];
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result));
            Unsafe.CopyBlockUnaligned(ref destination, ref Unsafe.AsRef(in source), (uint)size);
            return result;
        }
        return [Unsafe.ReadUnaligned<T>(in source)];
    }

#endif

#if NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static T[] CopyLargeArray<T>(ref readonly byte source, int count, int byteCount)
    {
        var result = GC.AllocateUninitializedArray<T>(count);
        ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result));
        MemoryMarshal.CreateReadOnlySpan(in source, byteCount)
            .CopyTo(MemoryMarshal.CreateSpan(ref destination, byteCount));
        return result;
    }
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static List<T>? ReadList<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
#if NET9_0_OR_GREATER
        if (typeof(TReader) == typeof(SpanReader) && typeof(TGuard) == typeof(TrustedSecurityGuard)
            && TReader.IsHostLittleEndian && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && TFormatter.IsRawLayout && TFormatter.FixedSize == Unsafe.SizeOf<T>()
            && TFormatter.MinWireSize == TFormatter.FixedSize
            && Unsafe.As<TReader, SpanReader>(ref reader).TryReadShortOrMediumCollectionBody(Unsafe.SizeOf<T>(), out int rawCount, out var body))
        {
            var rawList = new List<T>(rawCount);
            CollectionsMarshal.SetCount(rawList, rawCount);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(rawList)));
            if (body.Length >= 4096)
                body.CopyTo(MemoryMarshal.CreateSpan(ref destination, body.Length));
            else
                Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), (uint)body.Length);
            return rawList;
        }
#endif
        int count = ReadCount<TReader, TGuard, T, TFormatter>(ref reader, ref guard);
        if (count < 0) return null;
        var list = new List<T>(count);
        CollectionsMarshal.SetCount(list, count);
        ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, CollectionsMarshal.AsSpan(list), ref tracker, ref guard);
        return list;
    }

    internal const int SmallCollectionCapacity = 16;

    [InlineArray(SmallCollectionCapacity)]
    private struct SmallCollectionBuffer<T>
    {
        private T _first;
    }

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    internal static void WriteLinkedList<TWriter, TTracker, T, TFormatter>(
        ref TWriter writer, LinkedList<T> value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int count = value.Count;
        writer.WriteCollectionHeader(count);
        if (typeof(TWriter) == typeof(SpanWriter) && TWriter.IsHostLittleEndian
            && typeof(TFormatter) == typeof(ScalarFormatter<int>) && count != 0
            && count <= Unsafe.As<TWriter, SpanWriter>(ref writer).Remaining / sizeof(int))
        {
            int bytes = count * sizeof(int);
            ref byte body = ref writer.Reserve(bytes);
            int offset = 0;
            foreach (var item in value)
            {
                if (offset == bytes) ThrowCollectionModified();
                TFormatter.WriteFixed(ref Unsafe.Add(ref body, offset), in item, true);
                offset += sizeof(int);
            }
            if (offset != bytes) ThrowCollectionModified();
            writer.Advance(bytes);
            return;
        }

        if (!typeof(T).IsValueType && TFormatter.ReadsLikeRoot && typeof(TTracker) == typeof(NullReferenceTracker) && count > 0)
        {
            var formatter = FormatterCache<T>.Instance;
            if (typeof(TWriter) == typeof(BufferWriter))
            {
                ref var bw = ref Unsafe.As<TWriter, BufferWriter>(ref writer);
                foreach (var item in value)
                    formatter.WriteTo(ref bw, in item);
                return;
            }
            if (typeof(TWriter) == typeof(SpanWriter))
            {
                ref var sw = ref Unsafe.As<TWriter, SpanWriter>(ref writer);
                foreach (var item in value)
                    formatter.WriteTo(ref sw, in item);
                return;
            }
        }

        foreach (var item in value)
            TFormatter.Write(ref writer, in item, ref tracker);
    }

    internal static LinkedList<T>? ReadLinkedList<TReader, TTracker, TGuard, T, TFormatter>(
        ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int count = ReadCount<TReader, TGuard, T, TFormatter>(ref reader, ref guard);
        if (count < 0) return null;
        var result = new LinkedList<T>();
        if (typeof(TFormatter) == typeof(ScalarFormatter<int>) && typeof(TReader) == typeof(SpanReader)
            && TReader.IsHostLittleEndian && count != 0)
        {
            ref readonly byte body = ref reader.GetSpanRef(checked(count * sizeof(int)));
            for (int i = 0; i < count; i++)
                result.AddLast(TFormatter.ReadFixed(in Unsafe.Add(ref Unsafe.AsRef(in body), i * sizeof(int)), true));
            return result;
        }
        if (!typeof(T).IsValueType && TFormatter.ReadsLikeRoot && typeof(TReader) == typeof(SpanReader)
            && typeof(TTracker) == typeof(NullReferenceTracker) && typeof(TGuard) == typeof(TrustedSecurityGuard)
            && count > 0)
        {
            AppendNodes<T>(result, ref Unsafe.As<TReader, SpanReader>(ref reader), ref count);
        }
        for (int i = 0; i < count; i++)
            result.AddLast(TFormatter.Read(ref reader, ref tracker, ref guard));
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AppendNodes<T>(LinkedList<T> result, ref SpanReader reader, ref int remaining)
    {
        var formatter = FormatterCache<T>.Instance;
        while (remaining > 0)
        {
            result.AddLast(formatter.ReadFrom(ref reader));
            remaining--;
        }
    }

    // 大きな構造体の読み取り経路に、一時領域のスタック確保を持ち込まない。
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Stack<T> ReadSmallStack<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, int count, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        SmallCollectionBuffer<T> buffer = default;
        Span<T> elements = buffer[..count];
        ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, elements, ref tracker, ref guard);

        var stack = new Stack<T>(count);
        for (int i = elements.Length - 1; i >= 0; i--)
        {
            stack.Push(elements[i]);
        }
        return stack;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static FrozenSet<T> ReadSmallFrozenSet<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, int count, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        SmallCollectionBuffer<T> buffer = default;
        Span<T> elements = buffer[..count];
        ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, elements, ref tracker, ref guard);
        return FrozenSet.Create<T>(elements);
    }

    /// <summary>件数が既知の列挙を書く(件数とは別に要素数が食い違えば例外)。</summary>
    public static void WriteCollection<TWriter, TTracker, T, TFormatter>(ref TWriter writer, ICollection<T> source, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int count = source.Count;
        if (count <= 0)
        {
            writer.WriteCollectionHeader(0);
            return;
        }
        // インターフェースの列挙子(箱詰めされる)を使わず、借りた配列へ CopyTo で一度に写してから書く。
        // 固定長の要素は一括コピーになる。参照を含む要素は返す前に消す(利用者のオブジェクトを共有プールに残さない)
        T[] rented = ArrayPool<T>.Shared.Rent(count);
        try
        {
            source.CopyTo(rented, 0);
            WriteSpan<TWriter, TTracker, T, TFormatter>(ref writer, new ReadOnlySpan<T>(rented, 0, count), ref tracker);
        }
        catch (ArgumentException)
        {
            // CopyTo の途中で件数が変わった(書き込みと並行して変更された)
            ThrowCollectionModified();
        }
        finally
        {
            ArrayPool<T>.Shared.Return(rented, clearArray: RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        }
    }

    /// <summary>任意の列挙を書く。件数が取れない場合は一度配列化する。</summary>
    public static void WriteEnumerable<TWriter, TTracker, T, TFormatter>(ref TWriter writer, IEnumerable<T>? source, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        switch (source)
        {
            case null:
                writer.WriteNullCollectionHeader();
                return;
            case T[] array:
                WriteSpan<TWriter, TTracker, T, TFormatter>(ref writer, array, ref tracker);
                return;
            case List<T> list:
                WriteSpan<TWriter, TTracker, T, TFormatter>(ref writer, CollectionsMarshal.AsSpan(list), ref tracker);
                return;
            case ICollection<T> collection:
                WriteCollection<TWriter, TTracker, T, TFormatter>(ref writer, collection, ref tracker);
                return;
            default:
                WriteUnknownCount<TWriter, TTracker, T, TFormatter>(ref writer, source, ref tracker);
                return;
        }
    }

    // Intentionally omit AggressiveOptimization (and NoInlining): keeping Dynamic PGO measured +6.0% faster on .NET 11 FullJoin.
    private static void WriteUnknownCount<TWriter, TTracker, T, TFormatter>(ref TWriter writer, IEnumerable<T> source, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TFormatter : IFormatter<T>
    {
        var pool = ArrayPool<T>.Shared;
        bool clear = RuntimeHelpers.IsReferenceOrContainsReferences<T>();
        T[] buffer = Array.Empty<T>();
        int count = 0;
        try
        {
            // 列挙子の Dispose に副作用があっても、従来どおり列挙完了後の値を書く。
            foreach (T item in source)
            {
                if (count == buffer.Length)
                {
                    if (count == Array.MaxLength) throw new OutOfMemoryException();
                    int capacity = (int)Math.Clamp((long)count * 2, 16, Array.MaxLength);
                    T[] next = pool.Rent(capacity);
                    if (count > 0)
                    {
                        buffer.AsSpan().CopyTo(next);
                        pool.Return(buffer, clear);
                    }
                    buffer = next;
                }
                buffer[count++] = item;
            }
            WriteSpan<TWriter, TTracker, T, TFormatter>(ref writer, buffer.AsSpan(0, count), ref tracker);
        }
        finally
        {
            if (buffer.Length > 0) pool.Return(buffer, clear);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ThrowCollectionModified()
    {
        throw new InvalidOperationException("Collection was modified during serialization.");
    }
}
