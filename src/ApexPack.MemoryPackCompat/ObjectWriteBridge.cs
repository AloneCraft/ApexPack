using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ApexPack;
using ApexPack.Buffers;
using MemoryPack.Internal;

namespace MemoryPack;

/// <summary>
/// Type 指定の値を <see cref="PooledChunks"/> へ書く橋渡し(既存の値への読込にも使う)。型ごとに 1 つ作って <see cref="ConditionalWeakTable{TKey, TValue}"/> に置く
/// (型を強く握らないので、型のアセンブリをアンロードできる。Core の Type 指定の入口と同じ持ち方)。
/// </summary>
internal abstract class ObjectWriteBridge
{
    private static readonly ConditionalWeakTable<Type, ObjectWriteBridge> s_bridges = new();

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Type 指定の入口は実行時に型を閉じる")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "同上")]
    public static ObjectWriteBridge For(Type type)
        => s_bridges.GetValue(type, static t => (ObjectWriteBridge)Activator.CreateInstance(typeof(ObjectWriteBridge<>).MakeGenericType(t))!);

    /// <summary>値を型引数の型として書く。null は型の既定値として書く(値型は既定値、参照型は null)。</summary>
    public abstract void Write(ref PooledChunks destination, object? value);

    /// <summary>
    /// 既存の値を使って読む。使わない型なら何も読まずに false。箱の中の値は変えない。
    /// 値の型が違うときは、MemoryPack と同じく <see cref="InvalidCastException"/>。
    /// </summary>
    public abstract bool TryReadOver(ReadOnlySpan<byte> source, ref object? value, out int consumed);
}

internal sealed class ObjectWriteBridge<T> : ObjectWriteBridge
{
    public override void Write(ref PooledChunks destination, object? value)
    {
        T typed = value is null ? default! : (T)value;
        var writer = new BufferWriterAdapter<PooledChunks>(ref destination);
        FormatterCache<T>.Instance.WriteRoot(ref writer, in typed);
        writer.Flush();
    }

    public override bool TryReadOver(ReadOnlySpan<byte> source, ref object? value, out int consumed)
    {
        T existing = (T)value!;
        if (RootOverwrite<T>.IsSupported)
        {
            value = RootOverwrite<T>.Read(source, existing, out consumed);
            return true;
        }
        consumed = 0;
        return false;
    }
}

/// <summary>
/// 直列化の結果を、書込先へ渡すまで溜めておくバッファ。配列は <see cref="ArrayPool{T}"/> から借り、足りなくなったら次の配列へ進む
/// (伸ばすときに書き終えた分を写さない)。直列化が途中で失敗しても、書込先には何も書かれない。
/// </summary>
internal struct PooledChunks : IBufferWriter<byte>, IDisposable
{
    private const int FirstChunkSize = 16 * 1024;

    // 構造体の書込先へ 1 回に求める大きさの上限(型引数つきの入口が求める最小の大きさと同じ)
    private const int StructSpanSize = 4096;

    private byte[]? _current;
    private int _written;
    private List<(byte[] Array, int Length)>? _full;
    private long _fullBytes;

    public void Advance(int count)
    {
        _written += count;
        // byte[] を作る入口と同じく、配列 1 本に収まらない大きさは書かない
        if (_fullBytes + _written > Array.MaxLength) ThrowTooLarge(_fullBytes + _written);
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return _current.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return _current.AsSpan(_written);
    }

    private void Reserve(int sizeHint)
    {
        int size = Math.Max(sizeHint, 1);
        if (_current is not null && _current.Length - _written >= size) return;

        if (size > Array.MaxLength) ThrowTooLarge(_fullBytes + _written + size);
        long doubled = _current is null ? FirstChunkSize : (long)_current.Length * 2;
        var next = ArrayPool<byte>.Shared.Rent((int)Math.Min(Math.Max(doubled, size), Array.MaxLength));
        if (_current is not null)
        {
            (_full ??= []).Add((_current, _written));
            _fullBytes += _written;
        }
        _current = next;
        _written = 0;
    }

    [DoesNotReturn]
    private static void ThrowTooLarge(long required)
        => throw ThrowHelper.Own(new InvalidOperationException($"Serialized payload exceeds the maximum array length ({required} bytes)."));

    /// <summary>溜めた内容を書込先へ渡す。書込先は参照で受け取るので、構造体でも呼び出し元の変数に状態が反映される。</summary>
    public readonly void CopyTo<TBufferWriter>(ref TBufferWriter destination)
        where TBufferWriter : IBufferWriter<byte>
    {
        if (_full is not null)
        {
            foreach (var (array, length) in _full)
            {
                Write(ref destination, array.AsSpan(0, length));
            }
        }
        Write(ref destination, _current.AsSpan(0, _written));
    }

    private static void Write<TBufferWriter>(ref TBufferWriter destination, ReadOnlySpan<byte> source)
        where TBufferWriter : IBufferWriter<byte>
    {
        if (!typeof(TBufferWriter).IsValueType)
        {
            destination.Write(source);
            return;
        }

        // 拡張メソッドの Write は構造体を箱詰めして複製に書くので、呼び出し元の変数が変わらない。ここでは参照のまま書く
        do
        {
            var span = destination.GetSpan(Math.Min(source.Length, StructSpanSize));
            if (span.IsEmpty && !source.IsEmpty) throw new ArgumentOutOfRangeException(nameof(destination));
            int length = Math.Min(span.Length, source.Length);
            source[..length].CopyTo(span);
            destination.Advance(length);
            source = source[length..];
        }
        while (!source.IsEmpty);
    }

    public void Dispose()
    {
        if (_full is not null)
        {
            foreach (var (array, _) in _full) ArrayPool<byte>.Shared.Return(array);
        }
        if (_current is not null) ArrayPool<byte>.Shared.Return(_current);
        this = default;
    }
}
