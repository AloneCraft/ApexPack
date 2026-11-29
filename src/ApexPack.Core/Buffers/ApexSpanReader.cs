using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ApexPack.Buffers;

/// <summary>
/// <see cref="ReadOnlySpan{T}"/> から読む reader。範囲外は <see cref="InvalidOperationException"/>。
/// </summary>
public ref struct ApexSpanReader : IApexBufferReader
{
    private readonly ReadOnlySpan<byte> _span;
    private int _consumed;

    public static bool IsHostLittleEndian => BitConverter.IsLittleEndian;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApexSpanReader(ReadOnlySpan<byte> source)
    {
        _span = source;
        _consumed = 0;
    }

    public readonly int Consumed => _consumed;
    public readonly int Remaining => _span.Length - _consumed;

#if NET10_0
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadRawCollectionBody(int elementSize, out ReadOnlySpan<byte> body)
    {
        uint header;
        ref byte source = ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
        if (Remaining >= 3 && source == 0xFD)
        {
            header = ApexWire.ReadUInt16(in Unsafe.Add(ref source, 1), IsHostLittleEndian);
            _consumed += 3;
        }
        else
        {
            header = this.ReadCompactUInt();
        }

        if (header == 0)
        {
            body = default;
            return -1;
        }

        uint count = header - 1;
        ulong bytes = (ulong)count * (uint)elementSize;
        if (bytes > (uint)Remaining || count > int.MaxValue)
            ApexThrowHelper.ThrowInvalidLength((int)Math.Min(count, int.MaxValue));

        body = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed), (int)bytes);
        _consumed += (int)bytes;
        return (int)count;
    }

#endif

#if NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadFixedBody(byte header, int bodyLength, out ReadOnlySpan<byte> body)
    {
        body = default;
        if ((uint)bodyLength >= (uint)Remaining) return false;
        ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
        if (first != header) return false;
        body = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, 1), bodyLength);
        _consumed += 1 + bodyLength;
        return true;
    }
#endif

#if NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadLatin1Body(out ReadOnlySpan<byte> body)
    {
        body = default;
        int remaining = Remaining;
        if (remaining == 0) return false;

        ref byte source = ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
        uint header = source;
        int headerSize = 1;
        if (header == 0xFD && remaining >= 3)
        {
            header = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref source, 1));
            headerSize = 3;
        }
        else if (header > ApexWire.CompactOneByteMax)
        {
            return false;
        }

        if (header <= 1 || (header & 1) == 0) return false;
        int length = (int)(header >> 1);
        if (length > remaining - headerSize) return false;

        body = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, headerSize), length);
        _consumed += headerSize + length;
        return true;
    }
#endif

#if NET9_0 || NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadMediumCollectionBody(int elementSize, out int count, out ReadOnlySpan<byte> body)
    {
        count = 0;
        body = default;
        int remaining = Remaining;
        if (remaining < 3) return false;

        ref byte header = ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
        if (header != 0xFD) return false;
        int length = ApexWire.ReadUInt16(in Unsafe.Add(ref header, 1), IsHostLittleEndian) - 1;
        if (length <= 0) return false;

        ulong bytes = (ulong)(uint)length * (uint)elementSize;
        if (bytes > (uint)(remaining - 3)) return false;

        body = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref header, 3), (int)bytes);
        count = length;
        _consumed += 3 + (int)bytes;
        return true;
    }
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly byte GetSpanRef(int size)
    {
        if ((uint)size > (uint)(_span.Length - _consumed))
        {
            ThrowUnexpectedEndOfBuffer();
        }
        ref readonly byte p = ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
        _consumed += size;
        return ref p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly byte PeekByte()
    {
        if ((uint)_consumed >= (uint)_span.Length)
        {
            ThrowUnexpectedEndOfBuffer();
        }
        return Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
    }

    /// <summary>まだ読んでいない残りの領域。</summary>
    public readonly ReadOnlySpan<byte> RemainingSpan => _span.Slice(_consumed);

    /// <summary>
    /// 読み進めずに、現在位置の参照を返す。<paramref name="sizeHint"/> バイトが残っていることを確かめる。
    /// 読んだ後は <see cref="Advance"/> で位置を進める。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly ref readonly byte GetSpanReference(int sizeHint)
    {
        if ((uint)sizeHint > (uint)(_span.Length - _consumed))
        {
            ThrowUnexpectedEndOfBuffer();
        }
        return ref Unsafe.Add(ref MemoryMarshal.GetReference(_span), _consumed);
    }

    /// <summary>読み取り位置を進める。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        if ((uint)count > (uint)(_span.Length - _consumed))
        {
            ThrowUnexpectedEndOfBuffer();
        }
        _consumed += count;
    }

#if NET11_0
    // Only for callers that have already validated the complete fixed-width body.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AdvanceValidated(int count) => _consumed += count;
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ThrowUnexpectedEndOfBuffer()
    {
        throw new InvalidOperationException("Unexpected end of buffer while reading.");
    }
}

/// <summary>
/// <see cref="ApexBigEndianSimWriter"/> の出力を読む reader(反転経路の検証用)。
/// </summary>
public ref struct ApexBigEndianSimReader : IApexBufferReader
{
    private ApexSpanReader _inner;

    public static bool IsHostLittleEndian => false;

    public ApexBigEndianSimReader(ReadOnlySpan<byte> source) => _inner = new ApexSpanReader(source);

    public readonly int Consumed => _inner.Consumed;
    public readonly int Remaining => _inner.Remaining;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly byte GetSpanRef(int size) => ref _inner.GetSpanRef(size);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly byte PeekByte() => _inner.PeekByte();
}
