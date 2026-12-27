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
        where TElementFormatter : struct, IFormatter<T>
    {
        int size = T.ApexExactSize(in item);
        if ((uint)size >= Array.MaxLength)
            return null;

        var result = new byte[1 + size];
        var writer = new SpanWriter(result);
        var tracker = new NullReferenceTracker();
        writer.WriteCollectionHeader(1);
        TElementFormatter.Write(ref writer, in item, ref tracker);
        return result;
    }

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    public static byte[]? SerializeFixedBodies<T, TElementFormatter>(ReadOnlySpan<T> values, int nonNullSize)
        where T : class, ISerializePackable<T>
        where TElementFormatter : struct, IFormatter<T>
    {
        int count = values.Length;
        int header = Wire.CompactSize((uint)count + 1);
        if (count > (Array.MaxLength - header) / nonNullSize)
            return null;

        ref T first = ref MemoryMarshal.GetReference(values);
        for (int i = 0; i < count; i++)
        {
            if (Unsafe.Add(ref first, i) is null)
                return null;
        }

        var bytes = GC.AllocateUninitializedArray<byte>(header + count * nonNullSize);
        var writer = new SpanWriter(bytes);
        var tracker = new NullReferenceTracker();
        Sequence.WriteSpan<SpanWriter, NullReferenceTracker, T, TElementFormatter>(ref writer, values, ref tracker);

        // A slot can become null after the scan; the bounded writer then uses fewer bytes.
        if (writer.BytesWritten != bytes.Length)
            Array.Resize(ref bytes, writer.BytesWritten);
        return bytes;
    }
}

/// <summary>サイズを取得できるクラス要素を持つ、参照追跡なしのルート配列。</summary>
internal sealed class ExactSizeArrayFormatter<T, TElementFormatter> : Formatter<T[]?>
    where T : class, ISerializePackable<T>
    where TElementFormatter : struct, IFormatter<T>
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

    public override bool ReadsOver => true;

    public override T[]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[]? existing, ref TTracker tracker, ref TGuard guard)
        => Overwrite.Read<TReader, TTracker, TGuard, T[]?, ArrayFormatter<T, TElementFormatter>>(ref reader, existing, ref tracker, ref guard);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override T[]? ReadFrom(ref SpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);
    }

    public override T[]? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new SpanReader(source);
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }

    public override byte[] SerializeToArray(scoped in T[]? value)
    {
        if (!s_canWriteDirect || value is null)
            return s_general.SerializeToArray(in value);

        int length = value.Length;
        if (length == 1)
            return ExactSizeCollectionHelper.SerializeSingle<T, TElementFormatter>(value[0])
                ?? s_general.SerializeToArray(in value);

        if (_nonNullSize > 0 && length > 1)
            return ExactSizeCollectionHelper.SerializeFixedBodies<T, TElementFormatter>(value, _nonNullSize)
                ?? s_general.SerializeToArray(in value);

        return s_general.SerializeToArray(in value);
    }
}

/// <summary>サイズを取得できるクラス要素を持つ、参照追跡なしのルート List。</summary>
internal sealed class ExactSizeListFormatter<T, TElementFormatter> : Formatter<List<T>?>
    where T : class, ISerializePackable<T>
    where TElementFormatter : struct, IFormatter<T>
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

    public override bool ReadsOver => true;

    public override List<T>? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, List<T>? existing, ref TTracker tracker, ref TGuard guard)
        => Overwrite.Read<TReader, TTracker, TGuard, List<T>?, ListFormatter<T, TElementFormatter>>(ref reader, existing, ref tracker, ref guard);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override List<T>? ReadFrom(ref SpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ListFormatter<T, TElementFormatter>.Read(ref reader, ref tracker, ref guard);
    }

    public override List<T>? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new SpanReader(source);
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

        if (_nonNullSize > 0 && span.Length > 1)
            return ExactSizeCollectionHelper.SerializeFixedBodies<T, TElementFormatter>(span, _nonNullSize)
                ?? s_general.SerializeToArray(in value);

        return s_general.SerializeToArray(in value);
    }
}
