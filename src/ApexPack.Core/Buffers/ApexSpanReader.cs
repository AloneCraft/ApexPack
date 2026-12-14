using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ApexPack.Buffers;

/// <summary>
/// <see cref="ReadOnlySpan{T}"/> から読む reader。範囲外は <see cref="InvalidOperationException"/>。
/// </summary>
public ref struct ApexSpanReader : IApexBufferReader
{
    private ref byte _current;
    private int _remaining;
    private readonly int _length;

    public static bool IsHostLittleEndian => BitConverter.IsLittleEndian;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApexSpanReader(ReadOnlySpan<byte> source)
    {
        _current = ref MemoryMarshal.GetReference(source);
        _remaining = source.Length;
        _length = source.Length;
    }

    public readonly int Consumed => _length - _remaining;
    public readonly int Remaining => _remaining;

#if NET10_0
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadRawCollectionBody(int elementSize, out ReadOnlySpan<byte> body)
    {
        uint header;
        if (_remaining >= 3 && _current == 0xFD)
        {
            header = ApexWire.ReadUInt16(in Unsafe.Add(ref _current, 1), IsHostLittleEndian);
            _current = ref Unsafe.Add(ref _current, 3);
            _remaining -= 3;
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
        if (bytes > (uint)_remaining || count > int.MaxValue)
            ApexThrowHelper.ThrowInvalidLength((int)Math.Min(count, int.MaxValue));

        body = MemoryMarshal.CreateReadOnlySpan(in _current, (int)bytes);
        _current = ref Unsafe.Add(ref _current, (int)bytes);
        _remaining -= (int)bytes;
        return (int)count;
    }

#endif

#if NET9_0 || NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadFixedBody(byte header, int bodyLength, out ReadOnlySpan<byte> body)
    {
        body = default;
        if ((uint)bodyLength >= (uint)_remaining) return false;
        if (_current != header) return false;
        body = MemoryMarshal.CreateReadOnlySpan(in Unsafe.Add(ref _current, 1), bodyLength);
        _current = ref Unsafe.Add(ref _current, 1 + bodyLength);
        _remaining -= 1 + bodyLength;
        return true;
    }
#endif

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadLatin1Body(out ReadOnlySpan<byte> body)
    {
        body = default;
        int remaining = _remaining;
        if (remaining == 0) return false;

        ref byte source = ref _current;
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

        body = MemoryMarshal.CreateReadOnlySpan(in Unsafe.Add(ref source, headerSize), length);
        _current = ref Unsafe.Add(ref source, headerSize + length);
        _remaining = remaining - (headerSize + length);
        return true;
    }
#endif

#if NET9_0 || NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadMediumCollectionBody(int elementSize, out int count, out ReadOnlySpan<byte> body)
    {
        count = 0;
        body = default;
        int remaining = _remaining;
        if (remaining < 3) return false;

        ref byte header = ref _current;
        if (header != 0xFD) return false;
        int length = ApexWire.ReadUInt16(in Unsafe.Add(ref header, 1), IsHostLittleEndian) - 1;
        if (length <= 0) return false;

        ulong bytes = (ulong)(uint)length * (uint)elementSize;
        if (bytes > (uint)(remaining - 3)) return false;

        body = MemoryMarshal.CreateReadOnlySpan(in Unsafe.Add(ref header, 3), (int)bytes);
        count = length;
        _current = ref Unsafe.Add(ref header, 3 + (int)bytes);
        _remaining = remaining - (3 + (int)bytes);
        return true;
    }

#if NET9_0 || NET11_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadShortOrMediumCollectionBody(int elementSize, out int count, out ReadOnlySpan<byte> body)
    {
        count = 0;
        body = default;
        int remaining = _remaining;
        if (remaining == 0) return false;

        ref byte header = ref _current;
        int headerSize;
        int length;
        if (header is > 1 and <= (byte)ApexWire.CompactOneByteMax)
        {
            headerSize = 1;
            length = header - 1;
        }
        else
        {
            if (header != 0xFD || remaining < 3) return false;
            headerSize = 3;
            length = ApexWire.ReadUInt16(in Unsafe.Add(ref header, 1), IsHostLittleEndian) - 1;
        }
        if (length <= 0) return false;

        ulong bytes = (ulong)(uint)length * (uint)elementSize;
        if (bytes > (uint)(remaining - headerSize)) return false;

        body = MemoryMarshal.CreateReadOnlySpan(in Unsafe.Add(ref header, headerSize), (int)bytes);
        count = length;
        _current = ref Unsafe.Add(ref header, headerSize + (int)bytes);
        _remaining = remaining - (headerSize + (int)bytes);
        return true;
    }
#endif
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly byte ReadClassHead(int bodySize, out bool isNonNull)
    {
        int rem = _remaining;
        if (rem == 0) ThrowUnexpectedEndOfBuffer();
        ref byte cur = ref _current;
        if (cur == 0)
        {
            _current = ref Unsafe.Add(ref cur, 1);
            _remaining = rem - 1;
            isNonNull = false;
            return ref Unsafe.NullRef<byte>();
        }
        int total = 1 + bodySize;
        if ((uint)total > (uint)rem) ThrowUnexpectedEndOfBuffer();
        _current = ref Unsafe.Add(ref cur, total);
        _remaining = rem - total;
        isNonNull = true;
        return ref Unsafe.Add(ref cur, 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly byte ReadMaskedClassHead(int headSize, out bool isNonNull)
    {
        int rem = _remaining;
        if (rem == 0) ThrowUnexpectedEndOfBuffer();
        ref byte cur = ref _current;
        if (cur == 0)
        {
            _current = ref Unsafe.Add(ref cur, 1);
            _remaining = rem - 1;
            isNonNull = false;
            return ref Unsafe.NullRef<byte>();
        }
        if ((uint)headSize > (uint)rem) ThrowUnexpectedEndOfBuffer();
        _current = ref Unsafe.Add(ref cur, headSize);
        _remaining = rem - headSize;
        isNonNull = true;
        return ref cur;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly byte GetSpanRef(int size)
    {
        int rem = _remaining;
        if ((uint)size > (uint)rem)
        {
            ThrowUnexpectedEndOfBuffer();
        }
        ref readonly byte p = ref _current;
        _current = ref Unsafe.Add(ref _current, size);
        _remaining = rem - size;
        return ref p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly byte PeekByte()
    {
        if (_remaining <= 0)
        {
            ThrowUnexpectedEndOfBuffer();
        }
        return _current;
    }

    /// <summary>まだ読んでいない残りの領域。</summary>
    public readonly ReadOnlySpan<byte> RemainingSpan => MemoryMarshal.CreateReadOnlySpan(in _current, _remaining);

    /// <summary>
    /// 読み進めずに、現在位置の参照を返す。<paramref name="sizeHint"/> バイトが残っていることを確かめる。
    /// 読んだ後は <see cref="Advance"/> で位置を進める。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly ref readonly byte GetSpanReference(int sizeHint)
    {
        if ((uint)sizeHint > (uint)_remaining)
        {
            ThrowUnexpectedEndOfBuffer();
        }
        return ref _current;
    }

    /// <summary>読み取り位置を進める。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        int rem = _remaining;
        if ((uint)count > (uint)rem)
        {
            ThrowUnexpectedEndOfBuffer();
        }
        _current = ref Unsafe.Add(ref _current, count);
        _remaining = rem - count;
    }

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
