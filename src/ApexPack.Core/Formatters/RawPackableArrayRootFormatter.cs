#if NET9_0 || NET10_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>ワイヤとメモリ表現が一致する値型のルート配列。</summary>
internal sealed class RawPackableArrayRootFormatter<T> : ApexFormatter<T[]?> where T : ISerializePackable<T>
{
    private static readonly int s_elementSize = typeof(T).IsValueType && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
        && T.ApexIsRawLayout && T.ApexFixedSize == Unsafe.SizeOf<T>() ? Unsafe.SizeOf<T>() : -1;

    public override int RootRawArrayElementSize => s_elementSize;

#if NET10_0
    public override byte[] SerializeToArray(scoped in T[]? value)
    {
        var items = value;
        if (items is not null && (uint)items.Length < ApexWire.CompactOneByteMax)
        {
            int length = items.Length;
            if (length == 1)
            {
                var single = new byte[1 + Unsafe.SizeOf<T>()];
                single[0] = 2;
                ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                Unsafe.CopyBlockUnaligned(ref single[1], ref source, (uint)Unsafe.SizeOf<T>());
                return single;
            }
            int bodyLength = length * Unsafe.SizeOf<T>();
            // この直後にヘッダーと本文の全バイトを書き込む。
            var result = Unsafe.SizeOf<T>() == 128 && bodyLength >= 4096
                ? GC.AllocateUninitializedArray<byte>(1 + bodyLength)
                : new byte[1 + bodyLength];
            ref byte header = ref MemoryMarshal.GetArrayDataReference(result);
            header = (byte)(length + 1);
            if (length > 0)
            {
                ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref header, 1), ref source, (uint)bodyLength);
            }
            return result;
        }
        return ApexPackSerializer.SerializeRawArray(items, s_elementSize);
    }
#else
    public override byte[] SerializeToArray(scoped in T[]? value)
    {
#if NET9_0
        if (s_elementSize == 128 && value is { Length: 32 })
        {
            const int length = 32 * 128;
            var bytes = GC.AllocateUninitializedArray<byte>(1 + length);
            ref byte head = ref MemoryMarshal.GetArrayDataReference(bytes);
            head = 33;
            ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(value));
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref head, 1), ref source, length);
            return bytes;
        }
        if (s_elementSize == 16)
        {
            if (value is { Length: 32 }) return ApexPackSerializer.SerializeRaw16Array32(value);
            if (value is { Length: 1024 }) return ApexPackSerializer.SerializeRaw16Array1024(value);
        }
#elif NET11_0_OR_GREATER
        if (s_elementSize == 16 && value is { Length: 1 })
            return ApexPackSerializer.SerializeRaw16Single(value);
#endif
        return ApexPackSerializer.SerializeRawArray(value, s_elementSize);
    }
#endif

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[]? value, ref TTracker tracker)
        => ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);

    public override T[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => ArrayFormatter<T, PackableFormatter<T>>.Read(ref reader, ref tracker, ref guard);

    public override void WriteTo(ref ApexBufferWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    public override void WriteTo(ref ApexSpanWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    public override T[]? ReadFrom(ref ApexSpanReader reader)
    {
#if NET9_0 || NET11_0_OR_GREATER
        if (s_elementSize == 128 && BitConverter.IsLittleEndian && (uint)T.ApexMinBodySize <= 128
            && reader.TryReadFixedBody(33, 4096, out var wideBody))
        {
            var values = GC.AllocateUninitializedArray<T>(32);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(values));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(wideBody), 4096);
            return values;
        }
#endif
#if NET11_0_OR_GREATER
        if (s_elementSize == 16 && BitConverter.IsLittleEndian && reader.TryReadFixedBody(33, 512, out var body))
        {
            var values = GC.AllocateUninitializedArray<T>(32);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(values));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), 512);
            return values;
        }
#endif
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, PackableFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }

    public override T[]? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
#if NET11_0
        // 1要素の正規形式だけ、ヘッダーから本文末尾までまとめて検証する。
        if (Unsafe.SizeOf<T>() == 128 && s_elementSize == 128 && BitConverter.IsLittleEndian
            && source.Length == 129 && MemoryMarshal.GetReference(source) == 2 && (uint)T.ApexMinBodySize <= 128)
        {
            var single = new T[1];
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(single));
            Unsafe.CopyBlockUnaligned(ref destination, ref Unsafe.Add(ref MemoryMarshal.GetReference(source), 1), 128);
            consumed = 129;
            return single;
        }
        if (s_elementSize == 16 && BitConverter.IsLittleEndian
            && source.Length >= 513 && MemoryMarshal.GetReference(source) == 33)
        {
            var items = GC.AllocateUninitializedArray<T>(32);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
            Unsafe.CopyBlockUnaligned(ref destination, ref Unsafe.Add(ref MemoryMarshal.GetReference(source), 1), 512);
            consumed = 513;
            return items;
        }
#endif
        var reader = new ApexSpanReader(source);
#if NET9_0
        if (s_elementSize == 128 && source.Length >= 3 + 64 * 1024
            && reader.TryReadMediumCollectionBody(128, out int count, out var body))
        {
            if (body.Length >= 64 * 1024)
            {
                var array = GC.AllocateUninitializedArray<T>(count);
                ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
                body.CopyTo(MemoryMarshal.CreateSpan(ref destination, body.Length));
                consumed = reader.Consumed;
                return array;
            }

            reader = new ApexSpanReader(source);
        }
#elif NET10_0
        if (source is [var header, ..] && header <= ApexWire.CompactOneByteMax)
        {
            int length = header - 1;
            if (length <= 0)
            {
                consumed = 1;
                return length == 0 ? Array.Empty<T>() : null;
            }
            int byteCount = length * Unsafe.SizeOf<T>();
            if (byteCount < source.Length && (length == 1 || (uint)T.ApexMinBodySize <= (uint)Unsafe.SizeOf<T>()))
            {
                ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(source), 1);
                consumed = 1 + byteCount;
                if (length == 1)
                {
                    var single = new T[1];
                    ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(single));
                    Unsafe.CopyBlockUnaligned(ref destination, ref first, (uint)Unsafe.SizeOf<T>());
                    return single;
                }
                var items = s_elementSize == 128 && byteCount >= 4096
                    ? GC.AllocateUninitializedArray<T>(length)
                    : new T[length];
                ref byte target = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                Unsafe.CopyBlockUnaligned(ref target, ref first, (uint)byteCount);
                return items;
            }
        }
        if (s_elementSize == 16 && reader.TryReadMediumCollectionBody(16, out int count, out var body))
        {
            var array = GC.AllocateUninitializedArray<T>(count);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), (uint)body.Length);
            consumed = reader.Consumed;
            return array;
        }
        if (s_elementSize == 128 && source.Length >= 3 + 64 * 1024
            && reader.TryReadMediumCollectionBody(128, out int wideCount, out var wideBody))
        {
            if (wideBody.Length >= 64 * 1024)
            {
                consumed = reader.Consumed;
                return ApexSequence.CopyLargeArray<T>(in MemoryMarshal.GetReference(wideBody), wideCount, wideBody.Length);
            }
            reader = new ApexSpanReader(source);
        }
#endif
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }
}
#endif
