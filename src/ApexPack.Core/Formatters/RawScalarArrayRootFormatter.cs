#if NET9_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>int[] など、要素をメモリからそのまま写せるスカラー配列のルート。</summary>
/// <remarks>
/// 短い配列では、汎用経路の reader 初期化・参照追跡の枠・共有ジェネリックの型検索がコピーより重い。
/// ここでは 1・3 バイトの件数ヘッダーを入力から直接読む。リトルエンディアンでだけ割り当てる。
/// </remarks>
internal sealed class RawScalarArrayRootFormatter<T> : Formatter<T[]?> where T : unmanaged
{
    private static readonly int s_elementSize = ArrayFormatter<T, ScalarFormatter<T>>.RawElementSize == Unsafe.SizeOf<T>() ? Unsafe.SizeOf<T>() : -1;

    public override int RootRawArrayElementSize => s_elementSize;

    // 割り当て時に RootRawArrayElementSize が正だと確かめてある。ここでは JIT の定数になる SizeOf を使う。
    public override byte[] SerializeToArray(scoped in T[]? value)
    {
        if (Unsafe.SizeOf<T>() == 16)
        {
#if NET9_0
            if (value is { Length: 32 }) return Serializer.SerializeRaw16Array32(value);
            if (value is { Length: 1024 }) return Serializer.SerializeRaw16Array1024(value);
#elif NET11_0_OR_GREATER
            if (value is { Length: 1 }) return Serializer.SerializeRaw16Single(value);
#endif
        }
        return Serializer.SerializeRawArray(value, Unsafe.SizeOf<T>());
    }

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T[]? value, ref TTracker tracker)
        => ArrayFormatter<T, ScalarFormatter<T>>.Write(ref writer, in value, ref tracker);

    public override T[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => ArrayFormatter<T, ScalarFormatter<T>>.Read(ref reader, ref tracker, ref guard);

    public override bool ReadsOver => true;

    public override T[]? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, T[]? existing, ref TTracker tracker, ref TGuard guard)
        => Overwrite.Read<TReader, TTracker, TGuard, T[]?, ArrayFormatter<T, ScalarFormatter<T>>>(ref reader, existing, ref tracker, ref guard);

    public override void WriteTo(ref BufferWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, ScalarFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    public override void WriteTo(ref SpanWriter writer, scoped in T[]? value)
    {
        var tracker = new NullReferenceTracker();
        ArrayFormatter<T, ScalarFormatter<T>>.Write(ref writer, in value, ref tracker);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override T[]? ReadFrom(ref SpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, ScalarFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }

    public override T[]? Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        int available = source.Length;
        if (available > 0)
        {
            ref byte first = ref MemoryMarshal.GetReference(source);
            int headerSize = 1;
            int count = first;
            if (count > (int)Wire.CompactOneByteMax)
            {
                if (count != 0xFD || available < 3) goto General;
                count = Wire.ReadUInt16(in Unsafe.Add(ref first, 1), le: true);
                headerSize = 3;
            }
            count--;
            ulong byteCount = (ulong)(uint)count * (uint)Unsafe.SizeOf<T>();
            if (count > 0 && byteCount <= (ulong)(uint)(available - headerSize))
            {
                int bytes = (int)byteCount;
                consumed = headerSize + bytes;
                var items = GC.AllocateUninitializedArray<T>(count);
                Unsafe.CopyBlockUnaligned(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items)), ref Unsafe.Add(ref first, headerSize), (uint)bytes);
                return items;
            }
        }
    General:
        return DeserializeGeneral(source, out consumed);
    }

    // 空・null・長いヘッダー・途中切れは従来の処理に任せる
    [MethodImpl(MethodImplOptions.NoInlining)]
    private T[]? DeserializeGeneral(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new SpanReader(source);
        var value = ReadFrom(ref reader);
        consumed = reader.Consumed;
        return value;
    }
}
#endif
