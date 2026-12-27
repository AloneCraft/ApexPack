using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// 既存の値を使って読む処理(MemoryPack 互換の ref 引数と、互換型の生成コード用)。どの型を使い回すかは MemoryPack の規則に合わせる。
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class Overwrite
{
    /// <summary>既存の値があり、それを使う型なら <see cref="IFormatter{T}.ReadOver"/>、そうでなければ <see cref="IFormatter{T}.Read"/> で読む。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Read<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, T existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
        => existing is not null && TFormatter.ReadsOver
            ? TFormatter.ReadOver(ref reader, existing, ref tracker, ref guard)
            : TFormatter.Read(ref reader, ref tracker, ref guard);

    /// <summary>生成コード用: 固定長の構造体を、既存の値を渡して読む。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T ReadFixed<T>(ref readonly byte source, T existing, bool littleEndian)
        where T : ISerializePackable<T>
        => T.ApexReadFixedOver(in source, existing, littleEndian);

    /// <summary>長さが同じ配列は、その配列と要素を使い回す。違えば新しく作る。</summary>
    internal static T[]? ReadArray<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, T[] existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int count = Sequence.ReadCount<TReader, TGuard, T, TFormatter>(ref reader, ref guard);
        if (count < 0) return null;
        if (count == 0) return Array.Empty<T>();
        if (existing.Length == count)
        {
            ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, existing, ref tracker, ref guard);
            return existing;
        }
        var array = Sequence.AllocateArray<T, TFormatter>(count);
        Sequence.ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, array, ref tracker, ref guard);
        return array;
    }

    /// <summary>List は必ず使い回す。要素は、件数が違うときだけ重なる位置のものを使い回す(件数が同じなら空にしてから読む。MemoryPack と同じ)。</summary>
    internal static List<T>? ReadList<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, List<T> existing, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        int count = Sequence.ReadCount<TReader, TGuard, T, TFormatter>(ref reader, ref guard);
        if (count < 0) return null;
        if (existing.Count == count) existing.Clear();
        CollectionsMarshal.SetCount(existing, count);
        ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, CollectionsMarshal.AsSpan(existing), ref tracker, ref guard);
        return existing;
    }

    /// <summary>要素を、今ある値を使いながら順に読む。</summary>
    internal static void ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref TReader reader, scoped Span<T> elements, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
        where TFormatter : IFormatter<T>
    {
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() || !TFormatter.ReadsOver)
        {
            Sequence.ReadElements<TReader, TTracker, TGuard, T, TFormatter>(ref reader, elements, ref tracker, ref guard);
            return;
        }
        for (int i = 0; i < elements.Length; i++)
        {
            elements[i] = Read<TReader, TTracker, TGuard, T, TFormatter>(ref reader, elements[i], ref tracker, ref guard);
        }
    }
}
