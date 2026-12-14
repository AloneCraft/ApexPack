using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

internal static class ExactSizeCollectionHelper
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? SerializeSingle<T, TElementFormatter>(T item)
        where T : class, ISerializePackable<T>
        where TElementFormatter : struct, IApexFormatter<T>
    {
        int size = T.ApexExactSize(in item);
        if ((uint)size >= Array.MaxLength)
            return null;

        var result = new byte[1 + size];
        var writer = new ApexSpanWriter(result);
        var tracker = new NullReferenceTracker();
        writer.WriteCollectionHeader(1);
        TElementFormatter.Write(ref writer, in item, ref tracker);
        return result;
    }
}

/// <summary>サイズを取得できるクラス要素を持つ、参照追跡なしのルート配列。</summary>
internal sealed class ExactSizeArrayFormatter<T, TElementFormatter> : ApexFormatter<T[]?>
    where T : class, ISerializePackable<T>
    where TElementFormatter : struct, IApexFormatter<T>
{
    private static readonly bool s_canWriteDirect = T.ApexFixedSize < 0 && !T.ApexPreserveReferences;
    private static readonly FormatterAdapter<T[]?, ArrayFormatter<T, TElementFormatter>> s_general = new();

    private readonly int _nonNullSize;

    public ExactSizeArrayFormatter(int nonNullSize) => _nonNullSize = nonNullSize;

    public override int RootRawArrayElementSize => s_general.RootRawArrayElementSize;

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[]? value, ref TTracker tracker)
        => ArrayFormatter<T, TElementFormatter>.Write(ref writer, in value, ref tracker);

    public override T[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => ArrayFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override T[]? ReadFrom(ref ApexSpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);
    }

    public override T[]? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new ApexSpanReader(source);
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }

    public override byte[] SerializeToArray(scoped in T[]? value)
    {
        if (!s_canWriteDirect || value is not { Length: 1 } items)
            return s_general.SerializeToArray(in value);

        // 配列の要素は一度だけ取り出し、サイズの算出と書き込みに同じ値を使う。
        return ExactSizeCollectionHelper.SerializeSingle<T, TElementFormatter>(items[0])
            ?? s_general.SerializeToArray(in value);
    }
}

/// <summary>サイズを取得できるクラス要素を持つ、参照追跡なしのルート List。</summary>
internal sealed class ExactSizeListFormatter<T, TElementFormatter> : ApexFormatter<List<T>?>
    where T : class, ISerializePackable<T>
    where TElementFormatter : struct, IApexFormatter<T>
{
    private static readonly bool s_canWriteDirect = T.ApexFixedSize < 0 && !T.ApexPreserveReferences;
    private static readonly FormatterAdapter<List<T>?, ListFormatter<T, TElementFormatter>> s_general = new();

    private readonly int _nonNullSize;

    public ExactSizeListFormatter(int nonNullSize) => _nonNullSize = nonNullSize;

    public override int RootRawArrayElementSize => s_general.RootRawArrayElementSize;

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in List<T>? value, ref TTracker tracker)
        => ListFormatter<T, TElementFormatter>.Write(ref writer, in value, ref tracker);

    public override List<T>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => ListFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override List<T>? ReadFrom(ref ApexSpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ListFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);
    }

    public override List<T>? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new ApexSpanReader(source);
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }

    public override byte[] SerializeToArray(scoped in List<T>? value)
    {
        if (!s_canWriteDirect || value is null)
            return s_general.SerializeToArray(in value);

        var span = CollectionsMarshal.AsSpan(value);
        if (span.Length == 1)
            return ExactSizeCollectionHelper.SerializeSingle<T, TElementFormatter>(span[0])
                ?? s_general.SerializeToArray(in value);

        return s_general.SerializeToArray(in value);
    }
}
