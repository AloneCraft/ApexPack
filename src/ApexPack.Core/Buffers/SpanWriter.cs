using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ApexPack.Buffers;

/// <summary>
/// 固定長の <see cref="Span{T}"/> へ書き込む writer。容量不足は <see cref="InvalidOperationException"/>。
/// </summary>
public ref struct SpanWriter : IPackBufferWriter
{
    private ref byte _current;
    private int _remaining;
    private readonly int _length;

    public static bool IsHostLittleEndian => BitConverter.IsLittleEndian;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SpanWriter(Span<byte> destination)
    {
        _current = ref MemoryMarshal.GetReference(destination);
        _remaining = destination.Length;
        _length = destination.Length;
    }

    public readonly int BytesWritten => _length - _remaining;
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public readonly int Remaining => _remaining;
    public readonly ReadOnlySpan<byte> WrittenSpan
    {
        get
        {
            int written = _length - _remaining;
            return MemoryMarshal.CreateReadOnlySpan(in Unsafe.Subtract(ref _current, written), written);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte GetSpanRef(int size)
    {
        int rem = _remaining;
        if ((uint)size > (uint)rem)
        {
            ThrowBufferTooSmall();
        }
        ref byte p = ref _current;
        _current = ref Unsafe.Add(ref _current, size);
        _remaining = rem - size;
        return ref p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte Reserve(int maxSize)
    {
        if ((uint)maxSize > (uint)_remaining)
        {
            ThrowBufferTooSmall();
        }
        return ref _current;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        _current = ref Unsafe.Add(ref _current, count);
        _remaining -= count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowBufferTooSmall()
    {
        throw ThrowHelper.Own(new InvalidOperationException("Destination buffer is too small to complete the serialization operation."));
    }
}

/// <summary>
/// ワイヤ形式の反転経路を LE 機で検証するための writer。ネイティブ表現を BE とみなすため、
/// 出力は正規形の各数値フィールドをバイト反転したものになる。<see cref="BigEndianSimReader"/> で往復できる。
/// </summary>
public ref struct BigEndianSimWriter : IPackBufferWriter
{
    private SpanWriter _inner;

    public static bool IsHostLittleEndian => false;

    public BigEndianSimWriter(Span<byte> destination) => _inner = new SpanWriter(destination);

    public readonly int BytesWritten => _inner.BytesWritten;
    public readonly ReadOnlySpan<byte> WrittenSpan => _inner.WrittenSpan;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte GetSpanRef(int size) => ref _inner.GetSpanRef(size);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte Reserve(int maxSize) => ref _inner.Reserve(maxSize);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count) => _inner.Advance(count);
}
