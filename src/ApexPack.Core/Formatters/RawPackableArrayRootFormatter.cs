#if NET9_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>ワイヤとメモリ表現が一致する値型のルート配列。</summary>
internal sealed class RawPackableArrayRootFormatter<T> : Formatter<T[]?> where T : ISerializePackable<T>
{
    private static readonly int s_elementSize = typeof(T).IsValueType && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
        && T.ApexIsRawLayout && T.ApexFixedSize == Unsafe.SizeOf<T>() ? Unsafe.SizeOf<T>() : -1;

    public override int RootRawArrayElementSize => s_elementSize;

    // Intentionally omit AggressiveOptimization (and NoInlining): keeping Tiered Compilation / Dynamic PGO
    // was faster in benchmarks than eager Tier 1 compilation without profile data (see commit 4ff39e9).
    public override byte[] SerializeToArray(scoped in T[]? value)
    {
        var items = value;
        if (items is not null)
        {
            int length = items.Length;
            if ((uint)length < Wire.CompactOneByteMax)
            {
                if (length == 0) return [1];
                int bodyLength = length * Unsafe.SizeOf<T>();
                var result = bodyLength >= 4096
                    ? GC.AllocateUninitializedArray<byte>(1 + bodyLength)
                    : new byte[1 + bodyLength];
                ref byte header = ref MemoryMarshal.GetArrayDataReference(result);
                header = (byte)(length + 1);
                ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                if (bodyLength >= 4096)
                    MemoryMarshal.CreateReadOnlySpan(ref source, bodyLength)
                        .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref header, 1), bodyLength));
                else
                    Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref header, 1), ref source, (uint)bodyLength);
                return result;
            }
            if ((uint)length <= ushort.MaxValue - 1)
            {
                int bodyLength = checked(length * Unsafe.SizeOf<T>());
                var result = GC.AllocateUninitializedArray<byte>(checked(3 + bodyLength));
                ref byte header = ref MemoryMarshal.GetArrayDataReference(result);
                header = 0xFD;
                Wire.WriteUInt16(ref Unsafe.Add(ref header, 1), (ushort)(length + 1), le: true);
                ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                if (bodyLength >= 4096)
                    MemoryMarshal.CreateReadOnlySpan(ref source, bodyLength)
                        .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref header, 3), bodyLength));
                else
                    Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref header, 3), ref source, (uint)bodyLength);
                return result;
            }
        }
        return Serializer.SerializeRawArray(items, s_elementSize);
    }

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[]? value, ref TTracker tracker)
        => ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);

    public override T[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => ArrayFormatter<T, PackableFormatter<T>>.Read(ref reader, ref tracker, ref guard);

    public override bool ReadsOver => true;

    public override T[]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[]? existing, ref TTracker tracker, ref TGuard guard)
        => Overwrite.Read<TReader, TTracker, TGuard, T[]?, ArrayFormatter<T, PackableFormatter<T>>>(ref reader, existing, ref tracker, ref guard);

    public override void WriteTo(ref BufferWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    public override void WriteTo(ref SpanWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    public override T[]? ReadFrom(ref SpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, PackableFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }

    public override T[]? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        if (s_elementSize > 0 && BitConverter.IsLittleEndian && (uint)T.ApexMinBodySize <= (uint)Unsafe.SizeOf<T>())
        {
            if (source.Length > 0)
            {
                byte header = MemoryMarshal.GetReference(source);
                if (header <= Wire.CompactOneByteMax)
                {
                    int length = header - 1;
                    if (length <= 0)
                    {
                        consumed = 1;
                        return length == 0 ? Array.Empty<T>() : null;
                    }
                    int byteCount = length * Unsafe.SizeOf<T>();
                    if (byteCount < source.Length)
                    {
                        ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(source), 1);
                        consumed = 1 + byteCount;
                        var items = byteCount >= 512
                            ? GC.AllocateUninitializedArray<T>(length)
                            : new T[length];
                        ref byte target = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                        if (byteCount >= 4096)
                            MemoryMarshal.CreateReadOnlySpan(ref first, byteCount).CopyTo(MemoryMarshal.CreateSpan(ref target, byteCount));
                        else
                            Unsafe.CopyBlockUnaligned(ref target, ref first, (uint)byteCount);
                        return items;
                    }
                }
                else if (header == 0xFD && source.Length >= 3)
                {
                    int length = Wire.ReadUInt16(in Unsafe.Add(ref MemoryMarshal.GetReference(source), 1), le: true) - 1;
                    if (length > 0)
                    {
                        ulong byteCount = (ulong)(uint)length * (uint)Unsafe.SizeOf<T>();
                        if (byteCount <= (ulong)(uint)(source.Length - 3))
                        {
                            int bytes = (int)byteCount;
                            consumed = 3 + bytes;
                            var items = GC.AllocateUninitializedArray<T>(length);
                            ref byte target = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                            ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(source), 3);
                            if (bytes >= 4096)
                                MemoryMarshal.CreateReadOnlySpan(ref first, bytes).CopyTo(MemoryMarshal.CreateSpan(ref target, bytes));
                            else
                                Unsafe.CopyBlockUnaligned(ref target, ref first, (uint)bytes);
                            return items;
                        }
                    }
                }
            }
        }
        var reader = new SpanReader(source);
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }
}
#endif
