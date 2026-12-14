using System;
using System.Buffers;
#if NET9_0 || NET10_0
using System.Collections.Generic;
#endif
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// 型引数で合成するフォーマッタ(構造体)の契約。<c>ListFormatter&lt;T, ScalarFormatter&lt;int&gt;&gt;</c> のように組み合わせ、
/// 仮想呼び出しなしで任意のネストを表現する。インスタンスを持たないので型を握らない。
/// </summary>
public interface IApexFormatter<T>
{
    static abstract void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        where TWriter : struct, IApexBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct;

    static abstract T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IApexBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct;

    /// <summary>常に同じバイト数なら値、そうでなければ -1。</summary>
    static virtual int FixedSize => -1;

    /// <summary>LE 機のメモリ表現がワイヤ形式と一致するなら true。</summary>
    static virtual bool IsRawLayout => false;

    /// <summary>
    /// LE 機のメモリ表現の先頭 <see cref="FixedSize"/> バイトがワイヤ形式と一致し、残りは詰め物だけなら <see cref="FixedSize"/>、
    /// そうでなければ -1(<see cref="IsRawLayout"/> のときも <see cref="FixedSize"/>)。
    /// 例: (int, int, int) はメモリ上 16 バイト(後ろ 4 バイトが詰め物)、ワイヤは 12 バイト。先頭 12 バイトを写せばよい。
    /// </summary>
    static virtual int RawPrefixSize => -1;

    /// <summary>1 要素の最小バイト数(件数ヘッダー検査用)。</summary>
    static virtual int MinWireSize => 1;

    /// <summary>
    /// <see cref="Write"/> が書くバイト数が安く(走査なしで)分かるならその値、分からなければ -1。
    /// ルートの直列化は、分かれば正確な大きさの配列へ直接書く(作業バッファからの写しを省く)。
    /// </summary>
    static virtual int ExactSize(scoped in T value) => -1;

    /// <summary>
    /// 1 次元配列のフォーマッタで、要素のメモリ表現(LE)がそのままワイヤ形式になるなら要素のバイト数、そうでなければ -1。
    /// ルートの直列化は、件数ヘッダー + 要素の一括コピーで書く。
    /// </summary>
    static virtual int RawElementSize => -1;

    /// <summary>
    /// 要素の読み方が、型に登録されたルート用フォーマッタ(<see cref="ApexFormatterCache{T}.Instance"/>)の
    /// <see cref="ApexFormatter{T}.TryReadElements"/> と同じなら true([ApexPackable] の null を取り得る位置)。
    /// 参照型の要素の並びは、そちらへまとめて任せる(共有ジェネリックコードの要素ごとの実行時の検索を省く)。
    /// </summary>
    static virtual bool ReadsLikeRoot => false;

    static virtual void WriteFixed(ref byte destination, scoped in T value, bool littleEndian)
        => throw new NotSupportedException();

    static virtual T ReadFixed(ref readonly byte source, bool littleEndian)
        => throw new NotSupportedException();
}

/// <summary>
/// 実行時に解決されるフォーマッタ(ルート API と、ジェネリック型引数のメンバー用)。
/// 利用者が独自フォーマッタを作るときはこれを継承して <see cref="ApexFormatterCache{T}.Register"/> に渡す。
/// </summary>
public abstract class ApexFormatter<T>
{
    public abstract void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        where TWriter : struct, IApexBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct;

    public abstract T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IApexBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct;

    // ---- よく使う writer / reader の組み合わせ(追跡なし・信頼済み入力)の入口 ----
    // ジェネリックな仮想メソッド(Write / Read)は呼び出しのたびに実行時の検索が要るので、
    // 実行時に解決するフォーマッタ(CachedFormatter)からはこちらを呼ぶ。FormatterAdapter は具象のフォーマッタを直接呼ぶ。

    public virtual void WriteTo(ref ApexBufferWriter writer, scoped in T value)
    {
        var tracker = new NullReferenceTracker();
        Write(ref writer, in value, ref tracker);
    }

    public virtual void WriteTo(ref ApexSpanWriter writer, scoped in T value)
    {
        var tracker = new NullReferenceTracker();
        Write(ref writer, in value, ref tracker);
    }

    public virtual T ReadFrom(ref ApexSpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return Read(ref reader, ref tracker, ref guard);
    }

    /// <summary>
    /// 生成コード用: 追跡なし・信頼済み入力で、要素(null を取り得る位置の形式)を <paramref name="destination"/> の数だけ読む。
    /// 型を具体的に書いたコードで読めるときだけ実装して true を返す。既定は何もせず false(呼び出し側が要素ごとに読む)。
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public virtual bool TryReadElements(ref ApexSpanReader reader, scoped Span<T> destination) => false;

    /// <summary>
    /// 生成コード用: 追跡なしで、要素(null を取り得る位置の形式)を <paramref name="source"/> の数だけ書く。
    /// 型を具体的に書いたコードで書けるときだけ実装して true を返す。既定は何もせず false(呼び出し側が要素ごとに書く)。
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public virtual bool TryWriteElements(ref ApexBufferWriter writer, scoped ReadOnlySpan<T> source) => false;

    /// <inheritdoc cref="TryWriteElements(ref ApexBufferWriter, ReadOnlySpan{T})"/>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public virtual bool TryWriteElements(ref ApexSpanWriter writer, scoped ReadOnlySpan<T> source) => false;

    /// <summary>ルートで自動的に参照追跡を有効にするなら true。</summary>
    public virtual bool PreserveReferences => false;

    /// <summary>常に同じバイト数で表される型ならそのサイズ、そうでなければ -1(ルートの高速経路用)。</summary>
    public virtual int RootFixedSize => -1;

    /// <summary>LE 機でメモリ表現がそのままワイヤ形式になる固定長型なら true。</summary>
    public virtual bool RootIsRawLayout => false;

    /// <summary>固定長型を読む(<see cref="RootFixedSize"/> が 0 以上のときだけ呼ばれる)。</summary>
    public virtual T ReadFixedRoot(ref readonly byte source, bool littleEndian) => throw new NotSupportedException();

    /// <summary>固定長型で、メモリ表現の先頭がそのままワイヤ形式になるならそのバイト数、そうでなければ -1(ルートの高速経路用)。</summary>
    public virtual int RootRawPrefixSize => -1;

    /// <summary>1 次元配列で、要素をメモリからそのまま書けるなら要素のバイト数、そうでなければ -1(ルートの高速経路用)。</summary>
    public virtual int RootRawArrayElementSize => -1;

    /// <summary>固定長型を書く(<see cref="RootFixedSize"/> が 0 以上のときだけ呼ばれる)。</summary>
    public virtual void WriteFixedRoot(ref byte destination, scoped in T value, bool littleEndian) => throw new NotSupportedException();

    // ---- ルート API(非ジェネリックな仮想メソッド。static readonly 経由で呼ばれ、JIT が脱仮想化できる)----

    public virtual byte[] SerializeToArray(scoped in T value)
    {
        var buffer = ApexThreadBuffer.Rent();
        var writer = new ApexBufferWriter(buffer);
        try
        {
            WriteRoot(ref writer, in value);
            return writer.ToArray();
        }
        finally
        {
            writer.Dispose();
            ApexThreadBuffer.Return(buffer);
        }
    }

    public virtual int SerializeToSpan(Span<byte> destination, scoped in T value)
    {
        var writer = new ApexSpanWriter(destination);
        WriteRoot(ref writer, in value);
        return writer.BytesWritten;
    }

    public virtual void SerializeToBufferWriter(IBufferWriter<byte> destination, scoped in T value)
    {
        var writer = new ApexBufferWriterAdapter<IBufferWriter<byte>>(ref destination);
        WriteRoot(ref writer, in value);
        writer.Flush();
    }

    public virtual T Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new ApexSpanReader(source);
        var guard = new TrustedSecurityGuard();
        T value = ReadRoot(ref reader, ref guard);
        consumed = reader.Consumed;
        return value;
    }

    public virtual T DeserializeSafe(ReadOnlySpan<byte> source, in ApexSecurityOptions options, Func<string, Type?>? typeResolver)
    {
        var reader = new ApexSpanReader(source);
        var guard = new UntrustedSecurityGuard(options, typeResolver);
        return ReadRoot(ref reader, ref guard);
    }

    public virtual T DeserializeResolving(ReadOnlySpan<byte> source, Func<string, Type?> typeResolver)
    {
        var reader = new ApexSpanReader(source);
        var guard = new TrustedResolvingGuard(typeResolver);
        return ReadRoot(ref reader, ref guard);
    }

    public virtual byte[] SerializeWithReferences(scoped in T value)
    {
        var buffer = ApexThreadBuffer.Rent();
        var writer = new ApexBufferWriter(buffer);
        var tracker = new ActiveReferenceTracker();
        try
        {
            Write(ref writer, in value, ref tracker);
            return writer.ToArray();
        }
        finally
        {
            tracker.Dispose();
            writer.Dispose();
            ApexThreadBuffer.Return(buffer);
        }
    }

    public virtual T DeserializeWithReferences(ReadOnlySpan<byte> source)
    {
        var reader = new ApexSpanReader(source);
        var tracker = new ActiveReferenceTracker();
        var guard = new TrustedSecurityGuard();
        try
        {
            return Read(ref reader, ref tracker, ref guard);
        }
        finally
        {
            tracker.Dispose();
        }
    }

    /// <summary>ルートとして書く(参照追跡が必要な型なら追跡を有効にする)。任意の writer で使える。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteRoot<TWriter>(ref TWriter writer, scoped in T value)
        where TWriter : struct, IApexBufferWriter, allows ref struct
    {
        if (PreserveReferences)
        {
            var active = new ActiveReferenceTracker();
            try
            {
                Write(ref writer, in value, ref active);
            }
            finally
            {
                active.Dispose();
            }
            return;
        }
        var tracker = new NullReferenceTracker();
        Write(ref writer, in value, ref tracker);
    }

    /// <summary>ルートとして読む(参照追跡が必要な型なら追跡を有効にする)。任意の reader で使える。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T ReadRoot<TReader, TGuard>(ref TReader reader, ref TGuard guard)
        where TReader : struct, IApexBufferReader, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        if (PreserveReferences)
        {
            var active = new ActiveReferenceTracker();
            try
            {
                return Read(ref reader, ref active, ref guard);
            }
            finally
            {
                active.Dispose();
            }
        }
        var tracker = new NullReferenceTracker();
        return Read(ref reader, ref tracker, ref guard);
    }
}

/// <summary>
/// 合成フォーマッタを <see cref="ApexFormatter{T}"/> として包む。ルート API を具象型で上書きし、汎用仮想呼び出しを避ける。
/// </summary>
public sealed class FormatterAdapter<T, TFormatter> : ApexFormatter<T>
    where TFormatter : IApexFormatter<T>
{
    private readonly bool _preserveReferences;

    public FormatterAdapter() : this(false) { }

    public FormatterAdapter(bool preserveReferences) => _preserveReferences = preserveReferences;

    public override bool PreserveReferences => _preserveReferences;

    public override int RootFixedSize => _preserveReferences ? -1 : TFormatter.FixedSize;

    public override bool RootIsRawLayout
        => RootFixedSize >= 0 && TFormatter.IsRawLayout && BitConverter.IsLittleEndian && RootFixedSize == Unsafe.SizeOf<T>();

#if NET9_0
    // The fixed-size root call can remain out of line after the caller reaches Tier 1.
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    public override T ReadFixedRoot(ref readonly byte source, bool littleEndian) => TFormatter.ReadFixed(in source, littleEndian);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override void WriteFixedRoot(ref byte destination, scoped in T value, bool littleEndian) => TFormatter.WriteFixed(ref destination, in value, littleEndian);

    public override int RootRawArrayElementSize => !_preserveReferences && BitConverter.IsLittleEndian ? TFormatter.RawElementSize : -1;

    public override int RootRawPrefixSize => RootFixedSize >= 0 && BitConverter.IsLittleEndian ? TFormatter.RawPrefixSize : -1;

    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        => TFormatter.Write(ref writer, in value, ref tracker);

    public override T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => TFormatter.Read(ref reader, ref tracker, ref guard);

    public override void WriteTo(ref ApexBufferWriter writer, scoped in T value)
    {
        var tracker = new NullReferenceTracker();
        TFormatter.Write(ref writer, in value, ref tracker);
    }

    public override void WriteTo(ref ApexSpanWriter writer, scoped in T value)
    {
        var tracker = new NullReferenceTracker();
        TFormatter.Write(ref writer, in value, ref tracker);
    }

    public override T ReadFrom(ref ApexSpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return TFormatter.Read(ref reader, ref tracker, ref guard);
    }

    public override byte[] SerializeToArray(scoped in T value)
    {
        if (_preserveReferences) return SerializeWithReferences(in value);

#if NET11_0
        if (typeof(TFormatter) == typeof(ListFormatter<int, ScalarFormatter<int>>) && BitConverter.IsLittleEndian)
        {
            var list = Unsafe.As<T, System.Collections.Generic.List<int>?>(ref Unsafe.AsRef(in value));
            if (list is not null)
            {
                const int firstMediumLength = (int)ApexWire.CompactOneByteMax;
                const int lastMediumLength = ushort.MaxValue - 1;
                int count = list.Count;
                if (count is >= firstMediumLength and <= lastMediumLength)
                    return ApexPackSerializer.SerializeMediumIntList(list, count);
            }
        }
#endif

        if (BitConverter.IsLittleEndian && typeof(TFormatter) == typeof(SortedDictionaryFormatter<int, int, ScalarFormatter<int>, ScalarFormatter<int>>))
            return SortedIntDictionaryWire.Write(Unsafe.As<T, System.Collections.Generic.SortedDictionary<int, int>?>(ref Unsafe.AsRef(in value)));

        // 要素をメモリからそのまま書ける 1 次元配列(int[] など)は、件数ヘッダー + 一括コピーで直接書く
#if NET9_0 || NET11_0_OR_GREATER
        int elementSize = TFormatter.RawElementSize;
        if (elementSize > 0 && BitConverter.IsLittleEndian)
        {
            var array = Unsafe.As<Array>((object?)value);
#if NET9_0
            if (elementSize == 16)
            {
                if (array is { Length: 32 }) return ApexPackSerializer.SerializeRaw16Array32(array);
                if (array is { Length: 1024 }) return ApexPackSerializer.SerializeRaw16Array1024(array);
            }
#else
            if (elementSize == 16 && array is { Length: 1 })
                return ApexPackSerializer.SerializeRaw16Single(array);
#endif

            return ApexPackSerializer.SerializeRawArray(array, elementSize);
        }
#else
        if (TFormatter.RawElementSize > 0 && BitConverter.IsLittleEndian)
        {
            return ApexPackSerializer.SerializeRawArray(Unsafe.As<Array>((object?)value), TFormatter.RawElementSize);
        }
#endif

        int fixedSize = TFormatter.FixedSize;
        if (fixedSize >= 0)
        {
            var result = GC.AllocateUninitializedArray<byte>(fixedSize);
            if (fixedSize > 0)
            {
                TFormatter.WriteFixed(ref result[0], in value, BitConverter.IsLittleEndian);
            }
            return result;
        }

        // 書くバイト数が分かる(固定長要素の配列など)なら、正確な大きさの配列へ直接書く
        int exact = TFormatter.ExactSize(in value);
        if (exact >= 0)
        {
            var result = GC.AllocateUninitializedArray<byte>(exact);
            var direct = new ApexSpanWriter(result);
            var directTracker = new NullReferenceTracker();
            TFormatter.Write(ref direct, in value, ref directTracker);
            if (direct.BytesWritten != exact)
                throw new InvalidOperationException("The value changed while it was being serialized.");
            return result;
        }

        if (typeof(TFormatter) == typeof(StringBuilderFormatter)
            && StringBuilderFormatter.TrySerializeLargeChunk(Unsafe.As<T, System.Text.StringBuilder?>(ref Unsafe.AsRef(in value))) is { } chunkBytes)
        {
            return chunkBytes;
        }

        var buffer = ApexThreadBuffer.Rent();
        var writer = new ApexBufferWriter(buffer);
        try
        {
            var tracker = new NullReferenceTracker();
            TFormatter.Write(ref writer, in value, ref tracker);
            return writer.ToArray();
        }
        finally
        {
            writer.Dispose();
            ApexThreadBuffer.Return(buffer);
        }
    }

    public override T Deserialize(ReadOnlySpan<byte> source, out int consumed)
    {
        if (_preserveReferences)
        {
            var r = new ApexSpanReader(source);
            var active = new ActiveReferenceTracker();
            var g = new TrustedSecurityGuard();
            try
            {
                T v = TFormatter.Read(ref r, ref active, ref g);
                consumed = r.Consumed;
                return v;
            }
            finally
            {
                active.Dispose();
            }
        }

        int fixedSize = TFormatter.FixedSize;
        if (fixedSize >= 0)
        {
            if (source.Length < fixedSize) ApexSpanReader.ThrowUnexpectedEndOfBuffer();
            consumed = fixedSize;
            return TFormatter.ReadFixed(in MemoryMarshal.GetReference(source), BitConverter.IsLittleEndian);
        }

        var reader = new ApexSpanReader(source);
#if NET9_0
        // A canonical three-byte count starts at 252 elements. Short inputs can skip the header probe.
        const int minimumMediumIntArraySize = 3 + (int)ApexWire.CompactOneByteMax * sizeof(int);
#endif
        if (typeof(TFormatter) == typeof(ArrayFormatter<int, ScalarFormatter<int>>) && BitConverter.IsLittleEndian
#if NET9_0
            && source.Length >= minimumMediumIntArraySize
#endif
            && reader.TryReadMediumCollectionBody(sizeof(int), out int count, out var body))
        {
            int[] values = GC.AllocateUninitializedArray<int>(count);
            ref byte destination = ref Unsafe.As<int, byte>(ref MemoryMarshal.GetArrayDataReference(values));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), (uint)body.Length);
            consumed = reader.Consumed;
            // This formatter implements IApexFormatter<int[]?>, so T is int[].
            return Unsafe.As<int[], T>(ref values);
        }
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        T value = TFormatter.Read(ref reader, ref tracker, ref guard);
        consumed = reader.Consumed;
        return value;
    }
}

/// <summary>
/// 型ごとの実行時フォーマッタ。保持先はこのジェネリック型の static だけで、<see cref="Type"/> をキーにした表は作らない。
/// collectible な型 T で閉じたこのクラスの static は T と同じローダーに属し、T と一緒に解放される。
/// </summary>
public static class ApexFormatterCache<T>
{
    private static ApexFormatter<T>? s_registered;
    private static int s_created;

    /// <summary>
    /// フォーマッタを登録する。最初の使用より前(生成コードのモジュール初期化子など)に呼ぶこと。既に使用済みなら false。
    /// </summary>
    public static bool Register(ApexFormatter<T> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (Volatile.Read(ref s_created) != 0) return false;
        s_registered = formatter;
        return true;
    }

    /// <summary>この型のフォーマッタ。未登録なら既知の型から組み立てる。</summary>
    public static ApexFormatter<T> Instance
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Holder.Value;
    }

    private static class Holder
    {
        public static readonly ApexFormatter<T> Value = Create();

        private static ApexFormatter<T> Create()
        {
            Volatile.Write(ref s_created, 1);
            return s_registered ?? ApexFormatterRegistry.TryCreate<T>() ?? ApexFormatterResolver.Create<T>();
        }
    }
}

/// <summary>
/// ルート API 用の型ごとの定数。static readonly なので Tier1 の JIT では定数として畳み込まれ、
/// 固定長型は仮想呼び出しなしで読める。保持先は型ごとのジェネリック static だけ(型と一緒に解放される)。
/// </summary>
internal static class ApexRootInfo<T>
{
    public static readonly int FixedSize = ApexFormatterCache<T>.Instance.RootFixedSize;
    public static readonly bool IsRawLayout = ApexFormatterCache<T>.Instance.RootIsRawLayout;
    public static readonly int RawArrayElementSize = ApexFormatterCache<T>.Instance.RootRawArrayElementSize;
    public static readonly int RawPrefixSize = ApexFormatterCache<T>.Instance.RootRawPrefixSize;
#if NET10_0_OR_GREATER
    public static readonly bool CanCopyUnmanagedRoot = IsRawLayout && FixedSize == Unsafe.SizeOf<T>();
#endif
}

/// <summary>
/// <see cref="ApexFormatterCache{T}"/> へ委譲する合成フォーマッタ(型引数メンバーや独自登録型用)。
/// </summary>
public readonly struct CachedFormatter<T> : IApexFormatter<T>
{
    // 実行時に解決したフォーマッタが固定長なら、固定長として扱う(型ごとの static readonly なので Tier1 では定数になる)。
    // ジェネリック型の T のメンバーで、T が int などのときに一括コピーや仮想呼び出しなしの経路を使える。
    // 固定長の型は Write が書く内容と固定長表現が同じなので、形式は変わらない。

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        where TWriter : struct, IApexBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        int size = ApexRootInfo<T>.FixedSize;
        if (size >= 0)
        {
            WriteFixed(ref writer.GetSpanRef(size), in value, TWriter.IsHostLittleEndian);
            return;
        }
        // 追跡なしで、よく使う writer なら非ジェネリックな仮想メソッドを呼ぶ(型の比較は JIT 時に定数になる)
        if (typeof(TTracker) == typeof(NullReferenceTracker))
        {
            if (typeof(TWriter) == typeof(ApexBufferWriter))
            {
                ApexFormatterCache<T>.Instance.WriteTo(ref Unsafe.As<TWriter, ApexBufferWriter>(ref writer), in value);
                return;
            }
            if (typeof(TWriter) == typeof(ApexSpanWriter))
            {
                ApexFormatterCache<T>.Instance.WriteTo(ref Unsafe.As<TWriter, ApexSpanWriter>(ref writer), in value);
                return;
            }
        }
        ApexFormatterCache<T>.Instance.Write(ref writer, in value, ref tracker);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IApexBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        int size = ApexRootInfo<T>.FixedSize;
        if (size >= 0) return ReadFixed(in reader.GetSpanRef(size), TReader.IsHostLittleEndian);
        if (typeof(TReader) == typeof(ApexSpanReader) && typeof(TTracker) == typeof(NullReferenceTracker) && typeof(TGuard) == typeof(TrustedSecurityGuard))
        {
            return ApexFormatterCache<T>.Instance.ReadFrom(ref Unsafe.As<TReader, ApexSpanReader>(ref reader));
        }
        return ApexFormatterCache<T>.Instance.Read(ref reader, ref tracker, ref guard);
    }

    public static int FixedSize
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ApexRootInfo<T>.FixedSize;
    }

    public static bool IsRawLayout
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ApexRootInfo<T>.IsRawLayout;
    }

    public static int MinWireSize => ApexRootInfo<T>.FixedSize > 0 ? ApexRootInfo<T>.FixedSize : 0;

    public static int RawPrefixSize
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ApexRootInfo<T>.RawPrefixSize;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteFixed(ref byte destination, scoped in T value, bool littleEndian)
    {
        if (littleEndian && ApexRootInfo<T>.IsRawLayout)
        {
            Unsafe.WriteUnaligned(ref destination, value);
            return;
        }
        if (littleEndian && ApexRootInfo<T>.RawPrefixSize > 0)
        {
            ApexWire.CopySmall(ref destination, ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in value)), ApexRootInfo<T>.RawPrefixSize);
            return;
        }
        ApexFormatterCache<T>.Instance.WriteFixedRoot(ref destination, in value, littleEndian);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T ReadFixed(ref readonly byte source, bool littleEndian)
    {
        if (littleEndian && ApexRootInfo<T>.IsRawLayout) return Unsafe.ReadUnaligned<T>(in source);
        if (littleEndian && ApexRootInfo<T>.RawPrefixSize > 0) return ApexWire.ReadPrefix<T>(in source, ApexRootInfo<T>.RawPrefixSize);
        return ApexFormatterCache<T>.Instance.ReadFixedRoot(in source, littleEndian);
    }
}

/// <summary>
/// スレッドごとに 1 つの作業バッファを使い回す。使用中は取り出して null にするので再入しても共有しない。
/// 中身はバイトだけで、利用者のオブジェクトや型は保持しない。
/// </summary>
/// <summary>
/// 生成コード用: スレッドごとの作業バッファ(<see cref="ApexThreadBuffer"/>)の貸し借り。
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class ApexWorkBuffer
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Rent() => ApexThreadBuffer.Rent();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Return(byte[] buffer) => ApexThreadBuffer.Return(buffer);
}

internal static class ApexThreadBuffer
{
    private const int Size = 262144;

    [ThreadStatic]
    private static byte[]? t_buffer;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Rent()
    {
        var buffer = t_buffer;
        if (buffer is null) return GC.AllocateUninitializedArray<byte>(Size, pinned: true);
        t_buffer = null;
        return buffer;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Return(byte[] buffer) => t_buffer = buffer;
}


internal static class SortedIntDictionaryWire
{
#if NET9_0 || NET10_0 || NET11_0
    private static readonly bool HasPackedPairs = CheckPackedPairs();

    private static bool CheckPackedPairs()
    {
        if (Unsafe.SizeOf<System.Collections.Generic.KeyValuePair<int, int>>() != sizeof(ulong)) return false;
        var probe = new System.Collections.Generic.KeyValuePair<int, int>(0x01020304, 0x05060708);
        return Unsafe.As<System.Collections.Generic.KeyValuePair<int, int>, ulong>(ref probe) == 0x0506070801020304UL;
    }
#endif
#if NET9_0 || NET10_0
    internal static SortedDictionary<int, int>? Read(ReadOnlySpan<byte> source, out int consumed)
    {
        var reader = new ApexSpanReader(source);
        uint header = reader.ReadCompactUInt();
        if (header == 0)
        {
            consumed = reader.Consumed;
            return null;
        }

        var guard = new TrustedSecurityGuard();
        int count = DictionaryHelper.CheckCount(ref reader, ref guard, header - 1, sizeof(ulong));
        int byteCount = checked(count * sizeof(ulong));
        ref readonly byte body = ref reader.GetSpanRef(byteCount);
        if (count == SortedDictionaryAscending.TargetCount && SortedDictionaryAscending.TryBuildInt(in body) is { } sorted)
        {
            consumed = reader.Consumed;
            return sorted;
        }
        if (count == SortedDictionaryAscending.SmallCount && SortedDictionaryAscending.TryBuildSmallInt(in body) is { } small)
        {
            consumed = reader.Consumed;
            return small;
        }

        var dictionary = new SortedDictionary<int, int>();
        for (int offset = 0; offset < byteCount; offset += sizeof(ulong))
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref Unsafe.AsRef(in body), offset));
            dictionary.Add(unchecked((int)pair), unchecked((int)(pair >> 32)));
        }

        consumed = reader.Consumed;
        return dictionary;
    }
#endif

#if NET9_0 || NET10_0 || NET11_0
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    internal static byte[] Write(System.Collections.Generic.SortedDictionary<int, int>? value)
    {
        if (value is null) return [0];
        int count = value.Count;
        uint header = (uint)count + 1;
        int headerSize = ApexWire.CompactSize(header);
        var bytes = GC.AllocateUninitializedArray<byte>(checked(count * sizeof(ulong) + headerSize));
        ref byte first = ref MemoryMarshal.GetArrayDataReference(bytes);
        ApexWire.WriteCompact(ref first, header, le: true);
        if (count == SortedDictionaryAscending.TargetCount)
        {
            WritePooledPairs(value, ref Unsafe.Add(ref first, headerSize), count);
            return bytes;
        }

        int offset = headerSize;
        foreach (var entry in value)
        {
            if (offset == bytes.Length) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
            ulong pair = (uint)entry.Key | ((ulong)(uint)entry.Value << 32);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, offset), pair);
            offset += sizeof(ulong);
        }
        if (offset != bytes.Length) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
        return bytes;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WritePooledPairs(System.Collections.Generic.SortedDictionary<int, int> value, ref byte body, int count)
    {
        using var versionCheck = value.GetEnumerator();
        var pool = System.Buffers.ArrayPool<System.Collections.Generic.KeyValuePair<int, int>>.Shared;
        var pairs = pool.Rent(count);
        try
        {
            ((System.Collections.Generic.ICollection<System.Collections.Generic.KeyValuePair<int, int>>)value).CopyTo(pairs, 0);
            // CopyTo traverses the tree without the enumerator's version check.
            _ = versionCheck.MoveNext();
            if (value.Count != count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");

#if NET9_0 || NET10_0 || NET11_0
            if (HasPackedPairs)
            {
                ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(pairs.AsSpan(0, count));
                source.CopyTo(MemoryMarshal.CreateSpan(ref body, source.Length));
                return;
            }
#endif
            for (int i = 0; i < count; i++)
            {
                var pair = pairs[i];
                ulong bits = (uint)pair.Key | ((ulong)(uint)pair.Value << 32);
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref body, i * sizeof(ulong)), bits);
            }
        }
        finally
        {
            pool.Return(pairs);
        }
    }
}
