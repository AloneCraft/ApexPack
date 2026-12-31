using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ApexPack.Buffers;

/// <summary>
/// 自動伸長する writer。初期バッファを外部から受け取れ(スレッドローカルの再利用)、
/// 足りなくなったら書き終えたバッファはそのまま残して次のバッファ(倍の大きさ、<see cref="ArrayPool{T}"/> から)へ進む。
/// 伸長のたびにそれまでの内容を写さないので、大きな出力でも写しは最後の <see cref="ToArray"/> の 1 回だけになる。
/// 借りた配列は <see cref="Dispose"/> で返す。
/// </summary>
public ref struct BufferWriter : IPackBufferWriter, IDisposable
{
    private byte[] _buffer;
    private ref byte _current;
    private int _remaining;
    private bool _rented;

    // One growth needs only this inline segment. Longer payloads keep the rest in order.
    private Segment _first;
    private List<Segment>? _segments;
    private int _segmentBytes;

    private readonly record struct Segment(byte[] Array, int Length, bool Rented);

    public static bool IsHostLittleEndian => BitConverter.IsLittleEndian;

    public BufferWriter(int initialCapacity = 256)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(initialCapacity, 64));
        _current = ref MemoryMarshal.GetArrayDataReference(_buffer);
        _remaining = _buffer.Length;
        _rented = true;
        _segments = null;
        _segmentBytes = 0;
    }

    /// <summary>呼び出し側が所有する初期バッファで開始する。この配列はプールへ返さない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BufferWriter(byte[] initialBuffer)
    {
        _buffer = initialBuffer;
        _current = ref MemoryMarshal.GetArrayDataReference(initialBuffer);
        _remaining = initialBuffer.Length;
        _rented = false;
        _segments = null;
        _segmentBytes = 0;
    }

    private readonly int CurrentWritten => _buffer.Length - _remaining;

    public readonly int BytesWritten => _segmentBytes + CurrentWritten;

    /// <summary>書いた内容。伸長して複数のバッファにまたがる場合は、つなげた配列を作って返す。</summary>
    public readonly ReadOnlySpan<byte> WrittenSpan => _segmentBytes == 0 ? _buffer.AsSpan(0, CurrentWritten) : ToArray();

    /// <summary>書いた内容。伸長して複数のバッファにまたがる場合は、つなげた配列を作って返す。</summary>
    public readonly ReadOnlyMemory<byte> WrittenMemory => _segmentBytes == 0 ? _buffer.AsMemory(0, CurrentWritten) : ToArray();

    public readonly byte[] ToArray()
    {
        int written = CurrentWritten;
        int total = _segmentBytes + written;
        if (total == 0) return Array.Empty<byte>();
        var array = GC.AllocateUninitializedArray<byte>(total);
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(array);
        if (_segmentBytes == 0)
        {
            ref byte src = ref MemoryMarshal.GetArrayDataReference(_buffer);
            if (written >= 4096)
                MemoryMarshal.CreateReadOnlySpan(ref src, written)
                    .CopyTo(MemoryMarshal.CreateSpan(ref destination, written));
            else
                Unsafe.CopyBlockUnaligned(ref destination, ref src, (uint)written);
            return array;
        }
        CopySegment(ref destination, _first.Array, _first.Length);
        int offset = _first.Length;
        if (_segments is not null)
        {
            foreach (var segment in _segments)
            {
                CopySegment(ref Unsafe.Add(ref destination, offset), segment.Array, segment.Length);
                offset += segment.Length;
            }
        }
        if (written > 0)
        {
            CopySegment(ref Unsafe.Add(ref destination, offset), _buffer, written);
        }
        return array;
    }

    /// <summary>書いた内容がすべて、呼び出し側の渡した初期バッファの先頭に入っているなら true。</summary>
    internal readonly bool FitsInitialBuffer => _segmentBytes == 0 && !_rented;

    /// <summary>書いた内容を <paramref name="destination"/> の先頭へ写す(長さは <see cref="BytesWritten"/> 以上あること)。</summary>
    internal readonly void CopyTo(Span<byte> destination)
    {
        if (_segmentBytes != 0)
        {
            _first.Array.AsSpan(0, _first.Length).CopyTo(destination);
            destination = destination[_first.Length..];
            if (_segments is not null)
            {
                foreach (var segment in _segments)
                {
                    segment.Array.AsSpan(0, segment.Length).CopyTo(destination);
                    destination = destination[segment.Length..];
                }
            }
        }
        _buffer.AsSpan(0, CurrentWritten).CopyTo(destination);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopySegment(ref byte destination, byte[] source, int length)
    {
        ref byte src = ref MemoryMarshal.GetArrayDataReference(source);
        if (length >= 4096)
            MemoryMarshal.CreateReadOnlySpan(ref src, length)
                .CopyTo(MemoryMarshal.CreateSpan(ref destination, length));
        else
            Unsafe.CopyBlockUnaligned(ref destination, ref src, (uint)length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte GetSpanRef(int size)
    {
        if ((uint)size > (uint)_remaining)
        {
            Grow(size);
        }
        ref byte p = ref _current;
        _current = ref Unsafe.Add(ref _current, size);
        _remaining -= size;
        return ref p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte Reserve(int maxSize)
    {
        if ((uint)maxSize > (uint)_remaining)
        {
            Grow(maxSize);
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
    private void Grow(int size)
    {
        int written = CurrentWritten;
        long required = (long)_segmentBytes + written + (uint)size;
        if (size < 0 || required > Array.MaxLength)
        {
            throw ThrowHelper.Own(new InvalidOperationException($"Serialized payload exceeds the maximum array length ({required} bytes)."));
        }

        // 今のバッファは書いた分だけ残し、次のバッファへ進む(それまでの内容は写さない)
        int newCapacity = (int)Math.Min(Math.Max((long)_buffer.Length * 2, size), Array.MaxLength);
        if (written > 0 && _segmentBytes > 0)
            (_segments ??= new List<Segment>()).EnsureCapacity(_segments.Count + 1);
        var next = ArrayPool<byte>.Shared.Rent(newCapacity);
        if (written > 0)
        {
            var segment = new Segment(_buffer, written, _rented);
            if (_segmentBytes == 0) _first = segment;
            else _segments!.Add(segment);
            _segmentBytes += written;
        }
        else if (_rented)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
        }

        _buffer = next;
        _current = ref MemoryMarshal.GetArrayDataReference(next);
        _remaining = next.Length;
        _rented = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        if (_segmentBytes == 0 && !_rented)
        {
            _buffer = null!;
            _current = ref Unsafe.NullRef<byte>();
            _remaining = 0;
            return;
        }
        DisposeSlow();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DisposeSlow()
    {
        if (_segmentBytes != 0)
        {
            if (_first.Rented) ArrayPool<byte>.Shared.Return(_first.Array);
            _first = default;
            _segmentBytes = 0;
        }
        if (_segments is not null)
        {
            foreach (var segment in _segments)
            {
                if (segment.Rented) ArrayPool<byte>.Shared.Return(segment.Array);
            }
            _segments = null;
        }
        if (_rented && _buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
        }
        _buffer = null!;
        _current = ref Unsafe.NullRef<byte>();
        _remaining = 0;
        _rented = false;
    }
}

/// <summary>
/// <see cref="IBufferWriter{T}"/> へ直接書き込む writer。終了時に <see cref="Flush"/> を呼ぶこと。
/// 書き込み先は参照で持つので、構造体の <see cref="IBufferWriter{T}"/> でも呼び出し元の変数に状態が反映される。
/// </summary>
public ref struct BufferWriterAdapter<TBufferWriter> : IPackBufferWriter
    where TBufferWriter : IBufferWriter<byte>
{
    private ref TBufferWriter _target;
    private Span<byte> _current;
    private int _pending;
    private int _committed;

    public static bool IsHostLittleEndian => BitConverter.IsLittleEndian;

    public BufferWriterAdapter(ref TBufferWriter target)
    {
        _target = ref target;
        _current = default;
        _pending = 0;
        _committed = 0;
    }

    public readonly int BytesWritten => _committed + _pending;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte GetSpanRef(int size)
    {
        ref byte p = ref Reserve(size);
        _pending += size;
        return ref p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte Reserve(int maxSize)
    {
        if ((uint)maxSize > (uint)(_current.Length - _pending))
        {
            Acquire(maxSize);
        }
        return ref Unsafe.Add(ref MemoryMarshal.GetReference(_current), _pending);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count) => _pending += count;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Acquire(int size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size));
        Flush();
        _current = _target.GetSpan(Math.Max(size, 4096));
    }

    /// <summary>書き込み済みの領域を下位の <see cref="IBufferWriter{T}"/> へ確定する。</summary>
    public void Flush()
    {
        if (_pending > 0)
        {
            _target.Advance(_pending);
            _committed += _pending;
        }
        _pending = 0;
        _current = default;
    }
}
