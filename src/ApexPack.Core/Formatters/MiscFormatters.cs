using System;
using System.Buffers.Binary;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using ApexPack.Buffers;

namespace ApexPack;

internal static class DictionaryHelper
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CheckCount<TReader, TGuard>(ref TReader reader, ref TGuard guard, uint count, int minPairSize)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        if (count > int.MaxValue || (ulong)count * (uint)minPairSize > (uint)reader.Remaining)
        {
            ThrowHelper.ThrowInvalidLength((int)Math.Min(count, int.MaxValue));
        }
        guard.AddElements((int)count);
        return (int)count;
    }

    /// <summary>多次元配列の総要素数を検査する。</summary>
    public static int CheckTotal<TReader, TGuard>(ref TReader reader, ref TGuard guard, scoped ReadOnlySpan<uint> lengths, int minElementSize)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        ulong total = 1;
        foreach (uint length in lengths)
        {
            total *= length;
            if (total > int.MaxValue) ThrowHelper.ThrowInvalidLength(int.MaxValue);
        }
        if (total * (uint)minElementSize > (uint)reader.Remaining) ThrowHelper.ThrowInvalidLength((int)total);
        guard.AddElements((int)total);
        return (int)total;
    }
}

// ======================================================================
// Nullable 要素の配列・List: 件数ヘッダー + 存在ビットマップ + 存在する値だけ
// ======================================================================

internal static class NullableSequence
{
    public static void Write<TWriter, TTracker, T, TF>(ref TWriter writer, scoped ReadOnlySpan<T?> span, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where T : struct
        where TF : IFormatter<T>
    {
        bool le = TWriter.IsHostLittleEndian;
        int count = span.Length;
        int bitmapBytes = (int)(((uint)count + 7) >> 3);
        int size = TF.FixedSize;

        if (size >= 0)
        {
            bool vector = size > 0 && le && TF.IsRawLayout && NullableVector<T>.ValueSize == size;
            // 実際に存在する値の数は書きながら数える。ベクトルのストアに必要な最大幅を先に確保する。
            int max = checked(Wire.CompactMaxSize + bitmapBytes + count * size + 16);
            ref byte p = ref writer.Reserve(max);
            int header = Wire.WriteCompact(ref p, (uint)count + 1, le);
            ref byte bitmap = ref Unsafe.Add(ref p, header);
            ref byte values = ref Unsafe.Add(ref bitmap, bitmapBytes);
            ref T? src = ref MemoryMarshal.GetReference(span);
            int offset = 0;
            int start = 0;
            if (vector)
            {
                offset = NullableVector<T>.Write<TWriter>(ref src, count, ref bitmap, ref values, out start);
            }
            for (int b = start >> 3, i = start; b < bitmapBytes; b++, i += 8)
            {
                // 1 パス目: 8 要素ぶんの存在ビット(要素間に依存がない)
                int n = Math.Min(8, count - i);
                uint presence = 0;
                for (int j = 0; j < n; j++)
                {
                    presence |= (Unsafe.Add(ref src, i + j).HasValue ? 1u : 0u) << j;
                }
                Unsafe.Add(ref bitmap, b) = (byte)presence;

                // 2 パス目: 立っているビットだけをたどって値を書く(依存は書き込み位置の加算だけ)
                while (presence != 0)
                {
                    int j = BitOperations.TrailingZeroCount(presence);
                    TF.WriteFixed(ref Unsafe.Add(ref values, offset), Unsafe.Add(ref src, i + j).GetValueOrDefault(), le);
                    offset += size;
                    presence &= presence - 1;
                }
            }
            writer.Advance(header + bitmapBytes + offset);
            return;
        }

        writer.WriteCollectionHeader(count);
        ref byte bits = ref writer.GetSpanRef(bitmapBytes);
        Unsafe.InitBlockUnaligned(ref bits, 0, (uint)bitmapBytes);
        for (int i = 0; i < count; i++)
        {
            if (span[i].HasValue) Unsafe.Add(ref bits, i >> 3) |= (byte)(1 << (i & 7));
        }
        for (int i = 0; i < count; i++)
        {
            if (span[i].HasValue)
            {
                T v = span[i].GetValueOrDefault();
                TF.Write(ref writer, in v, ref tracker);
            }
        }
    }

    /// <summary>件数ヘッダーを読む。ビットマップ分のバイトが残っていることも確かめる。</summary>
    public static int ReadCount<TReader, TGuard>(ref TReader reader, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = reader.ReadCollectionHeader(ref guard, 0);
        if (count > 0 && ((int)(((uint)count + 7) >> 3)) > reader.Remaining) ThrowHelper.ThrowInvalidLength(count);
        return count;
    }

    public static void ReadElements<TReader, TTracker, TGuard, T, TF>(ref TReader reader, scoped Span<T?> destination, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where T : struct
        where TF : IFormatter<T>
    {
        bool le = TReader.IsHostLittleEndian;
        int count = destination.Length;
        int bitmapBytes = (int)(((uint)count + 7) >> 3);
        ref readonly byte bitmap = ref reader.GetSpanRef(bitmapBytes);
        int size = TF.FixedSize;

        if (size >= 0)
        {
            ref byte bits = ref Unsafe.AsRef(in bitmap);
            ref readonly byte values = ref ReadFixedValues(ref reader, count, bitmapBytes, size, ref bits, out int bytes);
            ReadFixedElements<T, TF>(destination, ref bits, in values, bytes, le);
            return;
        }

        // ビットマップはリーダーの内部領域を指すので、値を読む前に退避する
        byte[]? rented = null;
        Span<byte> copy = bitmapBytes <= 256 ? stackalloc byte[bitmapBytes] : (rented = ArrayPool<byte>.Shared.Rent(bitmapBytes)).AsSpan(0, bitmapBytes);
        MemoryMarshal.CreateReadOnlySpan(in bitmap, bitmapBytes).CopyTo(copy);
        for (int i = 0; i < count; i++)
        {
            destination[i] = (copy[i >> 3] & (1 << (i & 7))) != 0 ? TF.Read(ref reader, ref tracker, ref guard) : null;
        }
        if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref readonly byte ReadFixedValues<TReader>(ref TReader reader, int count, int bitmapBytes, int size,
        scoped ref byte bits, out int bytes)
        where TReader : struct, IPackBufferReader, allows ref struct
    {
        int present = 0;
        int wordEnd = bitmapBytes & ~7;
        for (int i = 0; i < wordEnd; i += 8)
            present += BitOperations.PopCount(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref bits, i)));
        for (int i = wordEnd; i < bitmapBytes; i++)
            present += BitOperations.PopCount(Unsafe.Add(ref bits, i));

        // 最後のバイトの余りビットが立っていたら不正(存在数と値の領域が食い違う)
        if ((count & 7) != 0 && (Unsafe.Add(ref bits, bitmapBytes - 1) >> (count & 7)) != 0)
            ThrowHelper.ThrowInvalidLength(count);
        bytes = checked(present * size);
        return ref reader.GetSpanRef(bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ReadFixedElements<T, TF>(Span<T?> destination, scoped ref byte bits,
        scoped in byte source, int bytes, bool le)
        where T : struct
        where TF : IFormatter<T>
    {
        int count = destination.Length;
        int bitmapBytes = (int)(((uint)count + 7) >> 3);
        int size = TF.FixedSize;
        if (bytes == 0 && size > 0)
        {
            destination.Clear();
            return;
        }
        ref byte values = ref Unsafe.AsRef(in source);
        ref T? dst = ref MemoryMarshal.GetReference(destination);
        int offset = 0;
        int start = 0;
        if (size > 0 && le && TF.IsRawLayout && NullableVector<T>.ValueSize == size)
            offset = NullableVector<T>.Read(ref dst, count, ref bits, ref values, bytes, out start);

        if (start >= count) return;

        // ベクトル経路が書き終えた後の領域を null にして、値のある要素だけ上書きする。
        destination.Slice(start).Clear();
        for (int b = start >> 3, i = start; b < bitmapBytes; b++, i += 8)
        {
            uint presence = Unsafe.Add(ref bits, b);
            while (presence != 0)
            {
                int j = BitOperations.TrailingZeroCount(presence);
                Unsafe.Add(ref dst, i + j) = TF.ReadFixed(in Unsafe.Add(ref values, offset), le);
                offset += size;
                presence &= presence - 1;
            }
        }
    }
}

/// <summary>T?[](存在ビットマップ + 存在する値だけ)。</summary>
public readonly struct NullableArrayFormatter<T, TF> : IFormatter<T?[]?>
    where T : struct
    where TF : IFormatter<T>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T?[]? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.WriteNullCollectionHeader(); return; }
        NullableSequence.Write<TWriter, TTracker, T, TF>(ref writer, value, ref tracker);
    }

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    public static T?[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = NullableSequence.ReadCount(ref reader, ref guard);
        if (count < 0) return null;
        if (count == 0) return Array.Empty<T?>();
        int size = TF.FixedSize;
        if (size >= 0 && !RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            int bitmapBytes = (int)(((uint)count + 7) >> 3);
            ref byte bits = ref Unsafe.AsRef(in reader.GetSpanRef(bitmapBytes));
            ref readonly byte values = ref NullableSequence.ReadFixedValues(ref reader, count, bitmapBytes, size, ref bits, out int bytes);
            var result = GC.AllocateUninitializedArray<T?>(count);
            NullableSequence.ReadFixedElements<T, TF>(result, ref bits, in values, bytes, TReader.IsHostLittleEndian);
            return result;
        }
        // 参照を含まない要素なら未初期化で確保してよい(ReadElements が全要素を書く)
        var array = RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? new T?[count] : GC.AllocateUninitializedArray<T?>(count);
        NullableSequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, array, ref tracker, ref guard);
        return array;
    }

    public static bool ReadsOver => true;

    public static T?[]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T?[]? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = NullableSequence.ReadCount(ref reader, ref guard);
        if (count < 0) return null;
        if (count == 0) return Array.Empty<T?>();
        var array = existing!.Length == count ? existing : new T?[count];
        NullableSequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, array, ref tracker, ref guard);
        return array;
    }
}

/// <summary>List&lt;T?&gt;(存在ビットマップ + 存在する値だけ)。</summary>
public readonly struct NullableListFormatter<T, TF> : IFormatter<List<T?>?>
    where T : struct
    where TF : IFormatter<T>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in List<T?>? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.WriteNullCollectionHeader(); return; }
        NullableSequence.Write<TWriter, TTracker, T, TF>(ref writer, CollectionsMarshal.AsSpan(value), ref tracker);
    }

    public static List<T?>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = NullableSequence.ReadCount(ref reader, ref guard);
        if (count < 0) return null;
        var list = new List<T?>(count);
        CollectionsMarshal.SetCount(list, count);
        NullableSequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, CollectionsMarshal.AsSpan(list), ref tracker, ref guard);
        return list;
    }

    public static bool ReadsOver => true;

    public static List<T?>? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, List<T?>? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = NullableSequence.ReadCount(ref reader, ref guard);
        if (count < 0) return null;
        CollectionsMarshal.SetCount(existing!, count);
        NullableSequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, CollectionsMarshal.AsSpan(existing), ref tracker, ref guard);
        return existing;
    }
}

// ======================================================================
// 多次元配列: CompactUInt(d0 + 1), CompactUInt(d1), ... の後に行優先で要素
// ======================================================================

internal static class MultiDim
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T> AsSpan<T>(Array array)
        => MemoryMarshal.CreateSpan(ref Unsafe.As<byte, T>(ref MemoryMarshal.GetArrayDataReference(array)), array.Length);

    public static int ExactSize<T, TF>(Array? value) where TF : IFormatter<T>
    {
        if (value is null) return 1;
        int elementSize = TF.FixedSize;
        if (elementSize < 0) return -1;

        int size = checked(value.Length * elementSize + Wire.CompactSize((uint)value.GetLength(0) + 1));
        for (int d = 1; d < value.Rank; d++)
        {
            size = checked(size + Wire.CompactSize((uint)value.GetLength(d)));
        }
        return size;
    }

    public static void Write<TWriter, TTracker, T, TF>(ref TWriter writer, Array? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TF : IFormatter<T>
    {
        if (value is null) { writer.WriteNullCollectionHeader(); return; }
        WriteLength(ref writer, (uint)value.GetLength(0) + 1);
        for (int d = 1; d < value.Rank; d++) WriteLength(ref writer, (uint)value.GetLength(d));
        if (ChangesSourceOnWrite<T, TF>.Value)
        {
            foreach (var item in AsSpan<T>(value))
            {
                T copy = item;
                TF.Write(ref writer, in copy, ref tracker);
            }
            return;
        }
        Sequence.WriteElements<TWriter, TTracker, T, TF>(ref writer, AsSpan<T>(value), ref tracker);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteLength<TWriter>(ref TWriter writer, uint length)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        => Wire.WriteCompact(ref writer.GetSpanRef(Wire.CompactSize(length)), length, TWriter.IsHostLittleEndian);

    /// <summary>各次元の長さを読む。null なら false。</summary>
    public static bool ReadLengths<TReader, TGuard, T, TF>(ref TReader reader, ref TGuard guard, scoped Span<uint> lengths)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TF : IFormatter<T>
    {
        uint first = reader.ReadCompactUInt();
        if (first == 0) return false;
        lengths[0] = first - 1;
        for (int d = 1; d < lengths.Length; d++) lengths[d] = reader.ReadCompactUInt();
        foreach (uint length in lengths)
        {
            if (length > int.MaxValue) ThrowHelper.ThrowInvalidLength(int.MaxValue);
        }
        DictionaryHelper.CheckTotal(ref reader, ref guard, lengths, TF.MinWireSize);
        return true;
    }

    /// <summary>既存の配列が、読む値と同じ大きさか。要素は型を確かめずに書くので、共変で渡された派生型の配列は例外にする。</summary>
    public static bool CanReuse(Array existing, scoped ReadOnlySpan<uint> lengths, Type type)
    {
        for (int d = 0; d < lengths.Length; d++)
        {
            if ((uint)existing.GetLength(d) != lengths[d]) return false;
        }
        if (existing.GetType() != type) throw new ArrayTypeMismatchException();
        return true;
    }
}

public readonly struct Array2DFormatter<T, TF> : IFormatter<T[,]?> where TF : IFormatter<T>
{
    public static int ExactSize(scoped in T[,]? value) => MultiDim.ExactSize<T, TF>(value);

    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[,]? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => MultiDim.Write<TWriter, TTracker, T, TF>(ref writer, value, ref tracker);

    public static T[,]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[2];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = new T[(int)l[0], (int)l[1]];
        Sequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }

    public static bool ReadsOver => true;

    public static T[,]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[,]? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[2];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = MultiDim.CanReuse(existing!, l, typeof(T[,])) ? existing! : new T[(int)l[0], (int)l[1]];
        Overwrite.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }
}

public readonly struct Array3DFormatter<T, TF> : IFormatter<T[,,]?> where TF : IFormatter<T>
{
    public static int ExactSize(scoped in T[,,]? value) => MultiDim.ExactSize<T, TF>(value);

    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[,,]? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => MultiDim.Write<TWriter, TTracker, T, TF>(ref writer, value, ref tracker);

    public static T[,,]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[3];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = new T[(int)l[0], (int)l[1], (int)l[2]];
        Sequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }

    public static bool ReadsOver => true;

    public static T[,,]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[,,]? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[3];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = MultiDim.CanReuse(existing!, l, typeof(T[,,])) ? existing! : new T[(int)l[0], (int)l[1], (int)l[2]];
        Overwrite.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }
}

public readonly struct Array4DFormatter<T, TF> : IFormatter<T[,,,]?> where TF : IFormatter<T>
{
    public static int ExactSize(scoped in T[,,,]? value) => MultiDim.ExactSize<T, TF>(value);

    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[,,,]? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => MultiDim.Write<TWriter, TTracker, T, TF>(ref writer, value, ref tracker);

    public static T[,,,]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[4];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = new T[(int)l[0], (int)l[1], (int)l[2], (int)l[3]];
        Sequence.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }

    public static bool ReadsOver => true;

    public static T[,,,]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[,,,]? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        Span<uint> l = stackalloc uint[4];
        if (!MultiDim.ReadLengths<TReader, TGuard, T, TF>(ref reader, ref guard, l)) return null;
        var array = MultiDim.CanReuse(existing!, l, typeof(T[,,,])) ? existing! : new T[(int)l[0], (int)l[1], (int)l[2], (int)l[3]];
        Overwrite.ReadElements<TReader, TTracker, TGuard, T, TF>(ref reader, MultiDim.AsSpan<T>(array), ref tracker, ref guard);
        return array;
    }
}

// ======================================================================
// ILookup / IGrouping
// ======================================================================

internal sealed class Grouping<TKey, TElement> : IGrouping<TKey, TElement>
{
    private readonly TElement[] _elements;

    public Grouping(TKey key, TElement[] elements)
    {
        Key = key;
        _elements = elements;
    }

    public TKey Key { get; }
    public IEnumerator<TElement> GetEnumerator() => ((IEnumerable<TElement>)_elements).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _elements.GetEnumerator();
}

/// <summary>ILookup&lt;TKey, TValue&gt;(グループ数、各グループのキーと要素列)。</summary>
public readonly struct LookupFormatter<TKey, TValue, FK, FV> : IFormatter<ILookup<TKey, TValue>?>
    where FK : IFormatter<TKey>
    where FV : IFormatter<TValue>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in ILookup<TKey, TValue>? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.WriteNullCollectionHeader(); return; }
        writer.WriteCollectionHeader(value.Count);
        foreach (var group in value)
        {
            TKey key = group.Key;
            FK.Write(ref writer, in key, ref tracker);
            Sequence.WriteEnumerable<TWriter, TTracker, TValue, FV>(ref writer, group, ref tracker);
        }
    }

    public static ILookup<TKey, TValue>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int count = reader.ReadCollectionHeader(ref guard, FK.MinWireSize + 1);
        if (count < 0) return null;
        // キーごとの要素列をそのまま束にする(要素ごとのハッシュと中間のリストを作らない)
        var lookup = new Lookup<TKey, TValue>(count);
        var repeats = default(Lookup<TKey, TValue>.RepeatedElements);
        for (int i = 0; i < count; i++)
        {
            TKey key = FK.Read(ref reader, ref tracker, ref guard);
            var elements = Sequence.ReadArray<TReader, TTracker, TGuard, TValue, FV>(ref reader, ref tracker, ref guard) ?? Array.Empty<TValue>();
            lookup.Add(key, elements, ref repeats);
        }
        lookup.AppendRepeated(ref repeats);
        return lookup;
    }
}

/// <summary>
/// 逆直列化で作る ILookup。グループは書いた順に並び、キーの検索は辞書で行う(null キーも扱う)。
/// 同じキーが 2 回現れた場合は要素を後ろに足す(Enumerable.ToLookup と同じ結果)。
/// </summary>
internal sealed class Lookup<TKey, TValue> : ILookup<TKey, TValue>
{
    private readonly List<Grouping> _groups;
    // ILookup のキー型は null を許容する。辞書には値型で包んだ非 null のキーを渡す。値は _groups の位置。
    private readonly Dictionary<ValueTuple<TKey>, int> _map;
    private int _nullGroup = -1;

    public Lookup(int capacity)
    {
        _groups = new List<Grouping>(capacity);
        _map = new Dictionary<ValueTuple<TKey>, int>(capacity);
    }

    /// <summary>グループを足す。既にあるキーの要素は <paramref name="repeats"/> に控え、<see cref="AppendRepeated"/> で結合する。</summary>
    public void Add(TKey key, TValue[] elements, ref RepeatedElements repeats)
    {
        int existing = FindOrRegister(key, _groups.Count);
        if (existing < 0) _groups.Add(new Grouping(key, elements));
        else if (elements.Length != 0) repeats.Add(existing, elements);
    }

    /// <summary>キーがあればグループの位置を返す。なければ <paramref name="next"/> の位置で登録して -1 を返す。</summary>
    private int FindOrRegister(TKey key, int next)
    {
        if (IsStandardKey && key is not null)
        {
            // 検索と登録を 1 回で行う。登録した項目には、例外の出る処理をはさまずに位置を入れる
            ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_map, ValueTuple.Create(key), out bool exists);
            if (exists) return slot;
            slot = next;
            return -1;
        }
        int existing = FindGroup(key);
        if (existing >= 0) return existing;
        if (key is null) _nullGroup = next;
        else _map.Add(ValueTuple.Create(key), next);
        return -1;
    }

    /// <summary>
    /// ハッシュ計算と等値比較に副作用がなく、例外も出ない標準のキー型か。
    /// ほかの型では呼び出しの回数が外から見えるので、検索と登録を分けたままにする。
    /// </summary>
    private static bool IsStandardKey
        => typeof(TKey) == typeof(string) || typeof(TKey).IsPrimitive || typeof(TKey).IsEnum
        || typeof(TKey) == typeof(decimal) || typeof(TKey) == typeof(Guid)
        || typeof(TKey) == typeof(DateTime) || typeof(TKey) == typeof(DateTimeOffset) || typeof(TKey) == typeof(TimeSpan)
        || typeof(TKey) == typeof(DateOnly) || typeof(TKey) == typeof(TimeOnly)
        || typeof(TKey) == typeof(Int128) || typeof(TKey) == typeof(UInt128);

    /// <summary>控えた要素を、現れた順に各グループの後ろへ足す。グループごとの配列の確保は 1 回で済む。</summary>
    public void AppendRepeated(ref RepeatedElements repeats)
    {
        var items = repeats.Items;
        if (items.IsEmpty) return;

        // 最初は足す要素の数、配列を広げた後は次に書く位置
        int[] rented = ArrayPool<int>.Shared.Rent(_groups.Count);
        var positions = rented.AsSpan(0, _groups.Count);
        positions.Clear();
        foreach (var (group, elements) in items) positions[group] = checked(positions[group] + elements.Length);
        for (int i = 0; i < positions.Length; i++)
        {
            if (positions[i] != 0) positions[i] = _groups[i].Grow(positions[i]);
        }
        foreach (var (group, elements) in items)
        {
            _groups[group].Set(positions[group], elements);
            positions[group] += elements.Length;
        }
        ArrayPool<int>.Shared.Return(rented);
        repeats.Release();
    }

    public int Count => _groups.Count;

    public IEnumerable<TValue> this[TKey key]
        => FindGroup(key) is >= 0 and var group ? _groups[group] : Array.Empty<TValue>();

    public bool Contains(TKey key) => FindGroup(key) >= 0;

    /// <summary>グループの位置。なければ -1。</summary>
    private int FindGroup(TKey key)
        => key is null ? _nullGroup : _map.TryGetValue(ValueTuple.Create(key), out int group) ? group : -1;

    public IEnumerator<IGrouping<TKey, TValue>> GetEnumerator()
    {
        foreach (var group in _groups) yield return group;
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// 2 回目以降に現れたキーの要素列。読み終えるまでグループの位置と組にして控える。
    /// 控えの配列はプールから借りる。読込の途中で例外が出たときは返さず、GC に任せる。
    /// </summary>
    internal struct RepeatedElements
    {
        private (int Group, TValue[] Elements)[]? _items;
        private int _count;

        public readonly ReadOnlySpan<(int Group, TValue[] Elements)> Items => _items.AsSpan(0, _count);

        public void Add(int group, TValue[] elements)
        {
            var pool = ArrayPool<(int, TValue[])>.Shared;
            if (_items is null)
            {
                _items = pool.Rent(16);
            }
            else if (_count == _items.Length)
            {
                var larger = pool.Rent(_count * 2);
                Items.CopyTo(larger);
                pool.Return(_items, clearArray: true);
                _items = larger;
            }
            _items[_count++] = (group, elements);
        }

        public void Release()
        {
            if (_items is not null) ArrayPool<(int, TValue[])>.Shared.Return(_items, clearArray: true);
            this = default;
        }
    }

    private sealed class Grouping : IGrouping<TKey, TValue>, IList<TValue>, IReadOnlyList<TValue>
    {
        private TValue[] _elements;

        public Grouping(TKey key, TValue[] elements)
        {
            Key = key;
            _elements = elements;
        }

        public TKey Key { get; }

        /// <summary>配列を <paramref name="additional"/> 件広げ、広げた部分の先頭の位置を返す。</summary>
        public int Grow(int additional)
        {
            int length = _elements.Length;
            Array.Resize(ref _elements, checked(length + additional));
            return length;
        }

        public void Set(int index, TValue[] elements) => elements.CopyTo(_elements, index);

        public int Count => _elements.Length;

        public bool IsReadOnly => true;

        public TValue this[int index]
        {
            get => _elements[index];
            set => throw new NotSupportedException();
        }

        public int IndexOf(TValue item) => Array.IndexOf(_elements, item);

        public bool Contains(TValue item) => Array.IndexOf(_elements, item) >= 0;

        public void CopyTo(TValue[] array, int arrayIndex) => _elements.CopyTo(array, arrayIndex);

        public IEnumerator<TValue> GetEnumerator() => ((IEnumerable<TValue>)_elements).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _elements.GetEnumerator();

        public void Add(TValue item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public void Insert(int index, TValue item) => throw new NotSupportedException();

        public bool Remove(TValue item) => throw new NotSupportedException();

        public void RemoveAt(int index) => throw new NotSupportedException();
    }
}

/// <summary>IGrouping&lt;TKey, TValue&gt;(キーと要素列)。</summary>
public readonly struct GroupingFormatter<TKey, TValue, FK, FV> : IFormatter<IGrouping<TKey, TValue>?>
    where FK : IFormatter<TKey>
    where FV : IFormatter<TValue>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in IGrouping<TKey, TValue>? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.GetSpanRef(1) = 0; return; }
        writer.GetSpanRef(1) = 1;
        TKey key = value.Key;
        FK.Write(ref writer, in key, ref tracker);
        Sequence.WriteEnumerable<TWriter, TTracker, TValue, FV>(ref writer, value, ref tracker);
    }

    public static IGrouping<TKey, TValue>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        if (reader.GetSpanRef(1) == 0) return null;
        TKey key = FK.Read(ref reader, ref tracker, ref guard);
        var elements = Sequence.ReadArray<TReader, TTracker, TGuard, TValue, FV>(ref reader, ref tracker, ref guard) ?? Array.Empty<TValue>();
        return new Grouping<TKey, TValue>(key, elements);
    }
}

// ======================================================================
// その他の BCL 型
// ======================================================================

/// <summary>Uri(OriginalString を文字列として)。</summary>
public readonly struct UriFormatter : IFormatter<Uri?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in Uri? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => StringCodec.Write(ref writer, value?.OriginalString);

    public static Uri? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        string? s = StringCodec.Read(ref reader);
        return s is null ? null : new Uri(s, UriKind.RelativeOrAbsolute);
    }
}

/// <summary>Version(0 = null、それ以外は成分数 + 1 と各成分)。</summary>
public readonly struct VersionFormatter : IFormatter<Version?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in Version? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.GetSpanRef(1) = 0; return; }
        int parts = value.Revision >= 0 ? 4 : value.Build >= 0 ? 3 : 2;
        writer.GetSpanRef(1) = (byte)(parts + 1);
        writer.WriteCompactUInt((uint)value.Major);
        writer.WriteCompactUInt((uint)value.Minor);
        if (parts >= 3) writer.WriteCompactUInt((uint)value.Build);
        if (parts >= 4) writer.WriteCompactUInt((uint)value.Revision);
    }

    public static Version? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int parts = reader.GetSpanRef(1) - 1;
        if (parts < 0) return null;
        int major = checked((int)reader.ReadCompactUInt());
        int minor = checked((int)reader.ReadCompactUInt());
        if (parts == 2) return new Version(major, minor);
        int build = checked((int)reader.ReadCompactUInt());
        if (parts == 3) return new Version(major, minor, build);
        return new Version(major, minor, build, checked((int)reader.ReadCompactUInt()));
    }
}

/// <summary>BigInteger(バイト数 + 2 の補数 LE)。</summary>
public readonly struct BigIntegerFormatter : IFormatter<BigInteger>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in BigInteger value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        int count = value.GetByteCount();
        writer.WriteCompactUInt((uint)count);
        var target = MemoryMarshal.CreateSpan(ref writer.GetSpanRef(count), count);
        value.TryWriteBytes(target, out _, isUnsigned: false, isBigEndian: false);
    }

    public static BigInteger Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        uint count = reader.ReadCompactUInt();
        if (count > (uint)reader.Remaining) ThrowHelper.ThrowInvalidLength((int)Math.Min(count, int.MaxValue));
        return new BigInteger(reader.ReadRaw((int)count), isUnsigned: false, isBigEndian: false);
    }
}

/// <summary>StringBuilder(文字列と同じ符号化)。</summary>
public readonly struct StringBuilderFormatter : IFormatter<StringBuilder?>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[]? TrySerializeLargeChunk(StringBuilder? value)
        => value is { Length: >= 32768 } ? TrySerializeChunk(value) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? TrySerializeChunk(StringBuilder value)
    {
        // 大きな単一チャンクは文字の作業配列へ集約せずに書ける。
        var chunks = value.GetChunks();
        if (!chunks.MoveNext() || chunks.Current.Length != value.Length) return null;

        ReadOnlySpan<char> chars = chunks.Current.Span;
        if (!Ascii.IsValid(chars)) return SerializeChunk(chars);

        // ASCII ならワイヤでの幅も確定するので、返す配列に直接書く。
        uint header = ((uint)chars.Length << 1) + 1;
        int headerSize = Wire.CompactSize(header);
        var bytes = GC.AllocateUninitializedArray<byte>(checked(headerSize + chars.Length));
        if (Ascii.FromUtf16(chars, bytes.AsSpan(headerSize), out _) != OperationStatus.Done) return null;
        Wire.WriteCompact(ref bytes[0], header, BitConverter.IsLittleEndian);
        return bytes;
    }

    private static byte[] SerializeChunk(ReadOnlySpan<char> chars)
    {
        var buffer = ThreadBuffer.Rent();
        var writer = new BufferWriter(buffer);
        try
        {
            StringCodec.WriteChars(ref writer, chars);
            return writer.ToArray();
        }
        finally
        {
            writer.Dispose();
            ThreadBuffer.Return(buffer);
        }
    }

    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in StringBuilder? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.GetSpanRef(1) = 0; return; }
        int length = value.Length;
        char[] buffer = ArrayPool<char>.Shared.Rent(Math.Max(length, 1));
        try
        {
            value.CopyTo(0, buffer, 0, length);
            StringCodec.WriteChars(ref writer, buffer.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    public static StringBuilder? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        return StringCodec.ReadStringBuilder(ref reader);
    }

    public static bool ReadsOver => true;

    public static StringBuilder? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, StringBuilder? existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        string? text = StringCodec.Read(ref reader);
        return text is null ? null : existing!.Clear().Append(text);
    }
}

/// <summary>
/// Type(アセンブリ修飾名)。解決は防御器(呼び出し単位)に任せ、名前から型へのキャッシュは持たない。
/// </summary>
public readonly struct TypeFormatter : IFormatter<Type?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in Type? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => StringCodec.Write(ref writer, value is null ? null : ShortNames.GetValue(value, static t => Shorten(t.AssemblyQualifiedName)));

    public static Type? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        string? name = StringCodec.Read(ref reader);
        if (name is null) return null;
        var type = guard.ResolveType(name);
        if (type is null) ThrowHelper.ThrowTypeNotResolved(name);
        return type;
    }

    /// <summary>
    /// 書き込む型名(アセンブリ名から Version / Culture / PublicKeyToken を除いたもの)。
    /// 型を強く握らない表(<see cref="System.Runtime.CompilerServices.ConditionalWeakTable{TKey, TValue}"/>)に置く。
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, string?> ShortNames = new();

    /// <summary>
    /// "NS.T`1[[NS.A, AsmA, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]], AsmB, Version=..." から
    /// 各アセンブリ名の ", Version=" 以降(次の ']' か末尾まで)を除く。読み取りは短い名前でも元の名前でも解決できる。
    /// </summary>
    internal static string? Shorten(string? name)
    {
        if (name is null) return null;
        const string marker = ", Version=";
        int index = name.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0) return name;
        var builder = new StringBuilder(name.Length);
        int position = 0;
        while (index >= 0)
        {
            builder.Append(name, position, index - position);
            int end = name.IndexOf(']', index);
            position = end < 0 ? name.Length : end;
            index = name.IndexOf(marker, position, StringComparison.Ordinal);
        }
        builder.Append(name, position, name.Length - position);
        return builder.ToString();
    }
}

/// <summary>CultureInfo(カルチャ名)。</summary>
public readonly struct CultureInfoFormatter : IFormatter<CultureInfo?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in CultureInfo? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => StringCodec.Write(ref writer, value?.Name);

    public static CultureInfo? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        string? name = StringCodec.Read(ref reader);
        return name is null ? null : CultureInfo.GetCultureInfo(name);
    }
}

/// <summary>TimeZoneInfo(ToSerializedString 形式)。</summary>
public readonly struct TimeZoneInfoFormatter : IFormatter<TimeZoneInfo?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in TimeZoneInfo? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        => StringCodec.Write(ref writer, value?.ToSerializedString());

    public static TimeZoneInfo? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        string? s = StringCodec.Read(ref reader);
        return s is null ? null : TimeZoneInfo.FromSerializedString(s);
    }
}

/// <summary>BitArray(ビット数 + 1 のヘッダーと詰めたビット列)。</summary>
public readonly struct BitArrayFormatter : IFormatter<BitArray?>
{
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in BitArray? value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.WriteNullCollectionHeader(); return; }
        int length = value.Length;
        writer.WriteCollectionHeader(length);
        int bytes = (int)(((uint)length + 7) >> 3);
        if (bytes == 0) return;
        int extraBits = length & 7;
#if NET10_0_OR_GREATER
        if (BitConverter.IsLittleEndian)
        {
            ref byte destination = ref writer.GetSpanRef(bytes);
            CollectionsMarshal.AsBytes(value).CopyTo(MemoryMarshal.CreateSpan(ref destination, bytes));
            // 元の BitArray は変更せず、書き込んだ末尾だけを正規化する。
            if (extraBits != 0) Unsafe.Add(ref destination, bytes - 1) &= (byte)((1 << extraBits) - 1);
            return;
        }
#endif
        // int 単位で写す(BitArray の内部と同じ単位なので速い)。LE 機では int 配列のバイト列がそのままワイヤの並びになる
        int words = (int)(((uint)length + 31) >> 5);
        int[] buffer = ArrayPool<int>.Shared.Rent(words);
        try
        {
            value.CopyTo(buffer, 0);
            if (!BitConverter.IsLittleEndian)
            {
                for (int i = 0; i < words; i++) buffer[i] = BinaryPrimitives.ReverseEndianness(buffer[i]);
            }
            var span = MemoryMarshal.AsBytes(buffer.AsSpan(0, words)).Slice(0, bytes);
            // 長さを超えるビットは 0 にして書く(内部に残っていても同じバイト列になるように)
            if (extraBits != 0) span[bytes - 1] &= (byte)((1 << extraBits) - 1);
            writer.WriteRaw(span);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(buffer);
        }
    }

    public static BitArray? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        uint header = reader.ReadCompactUInt();
        if (header == 0) return null;
        uint length = header - 1;
        int bytes = (int)((length + 7) >> 3);
        if (length > int.MaxValue || bytes > reader.Remaining) ThrowHelper.ThrowInvalidLength((int)Math.Min(length, int.MaxValue));
        var source = reader.ReadRaw(bytes);
#if NET10_0_OR_GREATER
        if (BitConverter.IsLittleEndian)
        {
            var value = new BitArray((int)length);
            var destination = CollectionsMarshal.AsBytes(value);
            source.CopyTo(destination);
            int extraBits = (int)(length & 7);
            if (extraBits != 0) destination[^1] &= (byte)((1 << extraBits) - 1);
            return value;
        }
#endif
        // int 配列へ直接写して作る(一時の byte[] を作らない)。使わないビットは 0 のまま
        var words = new int[(int)((length + 31) >> 5)];
        source.CopyTo(MemoryMarshal.AsBytes(words.AsSpan()));
        if (!BitConverter.IsLittleEndian)
        {
            for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReverseEndianness(words[i]);
        }
        int extra = (int)(length & 31);
        if (extra != 0) words[^1] &= (1 << extra) - 1;
        return new BitArray(words) { Length = (int)length };
    }
}
