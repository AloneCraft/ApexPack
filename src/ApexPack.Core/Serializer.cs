using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET9_0 || NET10_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif
#if NET11_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics.X86;
#endif
using System.Threading;
using System.Threading.Tasks;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// ApexPack の入口。
/// </summary>
/// <remarks>
/// [Packable] 型は制約付きオーバーロード(仮想呼び出しなし)、それ以外の型(List&lt;int&gt;、string など)は
/// <see cref="FormatterCache{T}"/> 経由で扱う。どちらも型をキーにした static な表を持たない。
/// </remarks>
public static class Serializer
{
    // ================= serialize =================

    /// <summary>[Packable] 型を byte 配列にする。固定長型は正確なサイズの配列へ直接書く。</summary>
    [OverloadResolutionPriority(1)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize<T>(scoped in T value) where T : ISerializePackable<T>
    {
        if (T.ApexPreserveReferences)
        {
            return SerializeWithReferencesCore(in value);
        }

        int fixedSize = T.ApexFixedSize;
        if (fixedSize >= 0)
        {
#if NET9_0_OR_GREATER
            var result = fixedSize is > 0 and <= 128
                ? new byte[fixedSize]
                : GC.AllocateUninitializedArray<byte>(fixedSize);
#else
            var result = GC.AllocateUninitializedArray<byte>(fixedSize);
#endif
            if (fixedSize > 0)
            {
                T.WriteFixed(ref MemoryMarshal.GetArrayDataReference(result), in value, BitConverter.IsLittleEndian);
            }
            return result;
        }

        // 書くバイト数が値によらず決まる型は、正確な大きさの配列へ直接書く
        int exact = T.ApexExactSize(in value);
        if (exact >= 0)
        {
            var result = GC.AllocateUninitializedArray<byte>(exact);
            var direct = new SpanWriter(result);
            var tracker = new NullReferenceTracker();
            T.SerializeWithTracker(ref direct, in value, ref tracker);
            return result;
        }

        return SerializeVariable(in value);
    }

#if NET9_0 || NET10_0 || NET11_0
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.NoInlining)]
#endif
    private static byte[] SerializeVariable<T>(scoped in T value) where T : ISerializePackable<T>
    {
        var buffer = ThreadBuffer.Rent();
        var writer = new BufferWriter(buffer);
        try
        {
            var tracker = new NullReferenceTracker();
            T.SerializeWithTracker(ref writer, in value, ref tracker);
            return writer.ToArray();
        }
        finally
        {
            writer.Dispose();
            ThreadBuffer.Return(buffer);
        }
    }

    /// <summary>任意の型(コレクション、文字列、BCL 型など)を byte 配列にする。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize<T>(T value)
    {
#if NET10_0_OR_GREATER
        // 値渡しのまま書くと、配列確保を挟んでも JIT が値をレジスターへ保持できる。
#if NET10_0
        if (Unsafe.SizeOf<T>() > 16 && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && RootInfo<T>.CanCopyUnmanagedRoot)
#else
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() && RootInfo<T>.CanCopyUnmanagedRoot)
#endif
        {
#if NET10_0_OR_GREATER
            var bytes = Unsafe.SizeOf<T>() is > 0 and <= 128 ? new byte[Unsafe.SizeOf<T>()] : GC.AllocateUninitializedArray<byte>(Unsafe.SizeOf<T>());
#else
            var bytes = GC.AllocateUninitializedArray<byte>(Unsafe.SizeOf<T>());
#endif
            Unsafe.WriteUnaligned(ref MemoryMarshal.GetArrayDataReference(bytes), value);
            return bytes;
        }
#endif
        return SerializeByRef(in value);
    }

    /// <summary>任意の型を参照で受け取り、<see cref="Serialize{T}(T)"/> と同じ形式の byte 配列にする。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] SerializeByRef<T>(scoped in T value)
    {
#if NET10_0
        if (Unsafe.SizeOf<T>() == 16 && !RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            && RootInfo<T>.IsRawLayout && RootInfo<T>.FixedSize == 16)
        {
            var bytes = new byte[16];
            Unsafe.CopyBlockUnaligned(ref MemoryMarshal.GetArrayDataReference(bytes), ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in value)), 16);
            return bytes;
        }
#endif
        // 固定長型は仮想呼び出しを通さずに書く(条件は型ごとの static readonly で、Tier1 では定数になる)。
        // 参照型は固定長にならないので調べない(参照型の共有コードでは static の参照ごとに実行時の検索が要るため)
        int fixedSize = typeof(T).IsValueType ? RootInfo<T>.FixedSize : -1;
        if (fixedSize >= 0)
        {
            var result = GC.AllocateUninitializedArray<byte>(fixedSize);
            if (fixedSize > 0)
            {
                ref byte destination = ref MemoryMarshal.GetArrayDataReference(result);
                if (RootInfo<T>.IsRawLayout || RootInfo<T>.RawPrefixSize == fixedSize)
                    Wire.CopySmall(ref destination, ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in value)), fixedSize);
                else FormatterCache<T>.Instance.WriteFixedRoot(ref destination, in value, BitConverter.IsLittleEndian);
            }
            return result;
        }
#if NET9_0_OR_GREATER
        if (typeof(T) == typeof(System.Collections.Generic.List<int>) && BitConverter.IsLittleEndian)
        {
            var list = Unsafe.As<T, System.Collections.Generic.List<int>?>(ref Unsafe.AsRef(in value));
            const int firstMediumLength = (int)Wire.CompactOneByteMax;
            const int lastMediumLength = ushort.MaxValue - 1;
            if (list is not null)
            {
                int count = list.Count;
                if (count is >= firstMediumLength and <= lastMediumLength && Int32ListRoot.UsesDirectWriter)
                    return SerializeMediumIntList(list, count);
            }
        }
#endif
        if (BitConverter.IsLittleEndian && typeof(T) == typeof(int[]) && Int32ArrayRoot.UsesDirectWriter)
        {
            var ints = Unsafe.As<T, int[]?>(ref Unsafe.AsRef(in value));
            const int firstMediumLength = (int)Wire.CompactOneByteMax;
            const int lastMediumLength = ushort.MaxValue - 1;
            if (ints is { Length: >= firstMediumLength and <= lastMediumLength })
            {
                int count = ints.Length;
                int bodySize = count * sizeof(int);
                var result = GC.AllocateUninitializedArray<byte>(3 + bodySize);
                ref byte dest = ref MemoryMarshal.GetArrayDataReference(result);
                dest = 0xFD;
                Wire.WriteUInt16(ref Unsafe.Add(ref dest, 1), (ushort)(count + 1), le: true);
                ref byte src = ref Unsafe.As<int, byte>(ref MemoryMarshal.GetArrayDataReference(ints));
                if (bodySize >= 4096)
                    MemoryMarshal.CreateReadOnlySpan(ref src, bodySize)
                        .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref dest, 3), bodySize));
                else
                    Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref dest, 3), ref src, (uint)bodySize);
                return result;
            }
            return SerializeRawArray(ints, sizeof(int));
        }
#if NET11_0_OR_GREATER
        if (BitConverter.IsLittleEndian && typeof(T) == typeof(BFloat16[]))
        {
            var array = Unsafe.As<T, BFloat16[]?>(ref Unsafe.AsRef(in value));
            // In this interval the existing count header always takes three bytes.
            const int firstMediumLength = (int)Wire.CompactOneByteMax;
            const int lastMediumLength = ushort.MaxValue - 1;
            if (array is { Length: >= firstMediumLength and <= lastMediumLength }
                && BFloat16ArrayRoot.UsesDirectWriter)
                return SerializeMediumBFloat16Array(array);
        }
#endif
        return FormatterCache<T>.Instance.SerializeToArray(in value);
    }

#if NET11_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] SerializeMediumBFloat16Array(BFloat16[] array)
    {
        const int headerSize = 3;
        int count = array.Length;
        int bodySize = count * sizeof(ushort);
        var result = GC.AllocateUninitializedArray<byte>(headerSize + bodySize);
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(result);
        destination = 0xFD;
        Wire.WriteUInt16(ref Unsafe.Add(ref destination, 1), (ushort)(count + 1), le: true);
        ref byte source = ref Unsafe.As<BFloat16, byte>(ref MemoryMarshal.GetArrayDataReference(array));
        if (bodySize >= 4096)
            MemoryMarshal.CreateReadOnlySpan(ref source, bodySize)
                .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, headerSize), bodySize));
        else
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, headerSize), ref source, (uint)bodySize);
        return result;
    }

    private static class BFloat16ArrayRoot
    {
        public static readonly bool UsesDirectWriter;

        static BFloat16ArrayRoot()
        {
            UsesDirectWriter =
                FormatterCache<BFloat16[]?>.Instance is RawScalarArrayRootFormatter<BFloat16>
                    or FormatterAdapter<BFloat16[]?, ArrayFormatter<BFloat16, ScalarFormatter<BFloat16>>> { PreserveReferences: false };
        }
    }
#endif

#if NET9_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static byte[] SerializeMediumIntList(System.Collections.Generic.List<int> list, int count)
    {
        const int headerSize = 3;
        ReadOnlySpan<int> values = CollectionsMarshal.AsSpan(list);
        if (values.Length != count)
            throw new InvalidOperationException("The value changed while it was being serialized.");
        int bodySize = count * sizeof(int);
        var result = GC.AllocateUninitializedArray<byte>(headerSize + bodySize);
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(result);
        destination = 0xFD;
        Wire.WriteUInt16(ref Unsafe.Add(ref destination, 1), (ushort)(count + 1), le: true);
        ref byte source = ref Unsafe.As<int, byte>(ref MemoryMarshal.GetReference(values));
        if (bodySize >= 4096)
            MemoryMarshal.CreateReadOnlySpan(ref source, bodySize)
                .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, headerSize), bodySize));
        else
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, headerSize), ref source, (uint)bodySize);
        if (list.Count != count)
            throw new InvalidOperationException("The value changed while it was being serialized.");
        return result;
    }

#endif

#if NET9_0_OR_GREATER
    private static class Int32ListRoot
    {
        public static readonly bool UsesDirectWriter =
            FormatterCache<System.Collections.Generic.List<int>?>.Instance is
                FormatterAdapter<System.Collections.Generic.List<int>?, ListFormatter<int, ScalarFormatter<int>>> { PreserveReferences: false };
    }
#endif
    private static class Int32ArrayRoot
    {
        public static readonly bool UsesDirectWriter;

        static Int32ArrayRoot()
        {
            // int[] の経路に入るまで、既定または登録済みフォーマッタを確定しない。
            UsesDirectWriter =
                FormatterCache<int[]?>.Instance is RawScalarArrayRootFormatter<int>
                    or FormatterAdapter<int[]?, ArrayFormatter<int, ScalarFormatter<int>>> { PreserveReferences: false };
        }
    }

    /// <summary>ArrayFormatter と同じ形式(CompactUInt(件数 + 1) + 要素、null は 0)を一度に書く。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] SerializeRawArray(Array? array, int elementSize)
    {
        if (array is null) return new byte[] { 0 };
        int length = array.Length;
#if NET10_0_OR_GREATER
        if (length == 32 && elementSize == 16)
            return SerializeRaw16Array32(array);
#endif
        if (length == 1)
        {
            ref byte source = ref MemoryMarshal.GetArrayDataReference(array);
#if !NET11_0_OR_GREATER
            if (elementSize == 16)
            {
                var single = new byte[17];
                single[0] = 2;
                Unsafe.CopyBlockUnaligned(ref single[1], ref source, 16);
                return single;
            }
#endif
            if (elementSize == 128)
            {
                var single = new byte[129];
                single[0] = 2;
                Unsafe.CopyBlockUnaligned(ref single[1], ref source, 128);
                return single;
            }
        }
        return SerializeRawArrayBody(array, length, elementSize);
    }

#if NET9_0 || NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] SerializeRaw16Array32(Array array)
    {
        var bytes = new byte[513];
        ref byte output = ref MemoryMarshal.GetArrayDataReference(bytes);
        output = 33;
        ref byte source = ref MemoryMarshal.GetArrayDataReference(array);
#if NET9_0
        Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref output, 1), ref source, 512);
#else
        if (Vector256.IsHardwareAccelerated)
            Copy512(ref Unsafe.Add(ref output, 1), ref source);
        else
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref output, 1), ref source, 512);
#endif
        return bytes;
    }
#endif

#if NET9_0
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] SerializeRaw16Array1024(Array array)
    {
        var bytes = GC.AllocateUninitializedArray<byte>(3 + 16384);
        ref byte output = ref MemoryMarshal.GetArrayDataReference(bytes);
        output = 0xFD;
        Wire.WriteUInt16(ref Unsafe.Add(ref output, 1), 1025, le: true);
        var source = MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(array), 16384);
        source.CopyTo(bytes.AsSpan(3));
        return bytes;
    }
#endif

#if NET10_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy512(ref byte destination, ref byte source)
    {
        for (nuint offset = 0; offset < 512; offset += 128)
        {
            Vector256.LoadUnsafe(ref source, offset).StoreUnsafe(ref destination, offset);
            Vector256.LoadUnsafe(ref source, offset + 32).StoreUnsafe(ref destination, offset + 32);
            Vector256.LoadUnsafe(ref source, offset + 64).StoreUnsafe(ref destination, offset + 64);
            Vector256.LoadUnsafe(ref source, offset + 96).StoreUnsafe(ref destination, offset + 96);
        }
    }
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] SerializeRawArrayBody(Array array, int length, int elementSize)
    {
#if NET9_0
        if (elementSize == sizeof(int) && length == 32)
        {
            const int bodyLength = 32 * sizeof(int);
            var direct = new byte[1 + bodyLength];
            direct[0] = 33;
            Unsafe.CopyBlockUnaligned(ref direct[1], ref MemoryMarshal.GetArrayDataReference(array), bodyLength);
            return direct;
        }
        if ((uint)length < Wire.CompactOneByteMax)
        {
            int bodyLength = checked(length * elementSize);
            var compact = GC.AllocateUninitializedArray<byte>(checked(1 + bodyLength));
            ref byte head = ref MemoryMarshal.GetArrayDataReference(compact);
            head = (byte)(length + 1);
            if (bodyLength != 0)
                CopyRawArrayBodyForNet9(ref Unsafe.Add(ref head, 1), ref MemoryMarshal.GetArrayDataReference(array),
                    bodyLength, elementSize);
            return compact;
        }
#elif NET10_0
        const int firstMediumLength = (int)Wire.CompactOneByteMax;
        const int lastMediumLength = ushort.MaxValue - 1;
        if (elementSize == sizeof(int) && length is >= firstMediumLength and <= lastMediumLength
            && array.GetType() == typeof(int[]))
        {
            const int countHeaderSize = 3;
            int bodySize = length * sizeof(int);
            var medium = GC.AllocateUninitializedArray<byte>(countHeaderSize + bodySize);
            ref byte head = ref MemoryMarshal.GetArrayDataReference(medium);
            head = 0xFD;
            Wire.WriteUInt16(ref Unsafe.Add(ref head, 1), (ushort)(length + 1), le: true);
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref head, countHeaderSize),
                ref MemoryMarshal.GetArrayDataReference(array), (uint)bodySize);
            return medium;
        }
#endif
        uint header = (uint)length + 1;
        int headerSize = Wire.CompactSize(header);
        int body = checked(length * elementSize);
        var result = GC.AllocateUninitializedArray<byte>(checked(headerSize + body));
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(result);
        Wire.WriteCompact(ref destination, header, le: true);
        if (body > 0)
        {
            ref byte output = ref Unsafe.Add(ref destination, headerSize);
            ref byte source = ref MemoryMarshal.GetArrayDataReference(array);
#if NET11_0_OR_GREATER
            // At 128 KiB, the regular copy was faster for the same-size int and raw struct payloads.
            const int streamingCopyThreshold = 256 * 1024;
            if (body >= streamingCopyThreshold && Avx.IsSupported)
            {
                CopyLargeArrayBody(ref output, ref source, body);
                return result;
            }
            if (body >= 4096)
            {
                MemoryMarshal.CreateReadOnlySpan(ref source, body)
                    .CopyTo(MemoryMarshal.CreateSpan(ref output, body));
                return result;
            }
#endif
#if NET9_0
            CopyRawArrayBodyForNet9(ref output, ref source, body, elementSize);
#else
            Unsafe.CopyBlockUnaligned(ref output, ref source, (uint)body);
#endif
        }
        return result;
    }

#if NET9_0
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyRawArrayBodyForNet9(ref byte destination, ref byte source, int byteCount, int elementSize)
    {
        if (elementSize == 128 && byteCount >= 4 * 1024)
        {
            MemoryMarshal.CreateReadOnlySpan(ref source, byteCount)
                .CopyTo(MemoryMarshal.CreateSpan(ref destination, byteCount));
            return;
        }
        Unsafe.CopyBlockUnaligned(ref destination, ref source, (uint)byteCount);
    }
#endif

#if NET11_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CopyLargeArrayBody(ref byte destination, ref byte source, int length)
    {
        const int lineSize = 64;
        fixed (byte* output = &destination, input = &source)
        {
            // Keep the header, prefix, and tail out of the cache lines written by streaming stores.
            int prefix = (int)((0 - (nuint)output) & (lineSize - 1));
            int end = length - (length - prefix) % lineSize;
            Unsafe.CopyBlockUnaligned(output, input, (uint)prefix);
            for (int offset = prefix; offset < end; offset += lineSize)
            {
                Avx.StoreAlignedNonTemporal(output + offset, Unsafe.ReadUnaligned<Vector256<byte>>(input + offset));
                Avx.StoreAlignedNonTemporal(output + offset + 32, Unsafe.ReadUnaligned<Vector256<byte>>(input + offset + 32));
            }
            Unsafe.CopyBlockUnaligned(output + end, input + end, (uint)(length - end));
            Sse.StoreFence();
        }
    }
#endif

#if NET11_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] SerializeRaw16Single(Array array)
    {
        var bytes = new byte[17];
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(bytes);
        destination = 2;
        Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, 1), ref MemoryMarshal.GetArrayDataReference(array), 16);
        return bytes;
    }
#endif

    /// <summary>[Packable] 型を <paramref name="destination"/> へ書き、書いたバイト数を返す(ヒープ割り当てなし)。</summary>
    [OverloadResolutionPriority(1)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Serialize<T>(Span<byte> destination, scoped in T value) where T : ISerializePackable<T>
    {
        var writer = new SpanWriter(destination);
        if (T.ApexPreserveReferences)
        {
            var active = new ActiveReferenceTracker();
            try
            {
                T.SerializeWithTracker(ref writer, in value, ref active);
            }
            finally
            {
                active.Dispose();
            }
            return writer.BytesWritten;
        }
        var tracker = new NullReferenceTracker();
        T.SerializeWithTracker(ref writer, in value, ref tracker);
        return writer.BytesWritten;
    }

    /// <summary>任意の型を <paramref name="destination"/> へ書き、書いたバイト数を返す。</summary>
    public static int Serialize<T>(Span<byte> destination, T value) => FormatterCache<T>.Instance.SerializeToSpan(destination, in value);

    /// <summary>任意の型を <see cref="IBufferWriter{T}"/> へ直接書く。</summary>
    public static void Serialize<T>(IBufferWriter<byte> destination, T value) => FormatterCache<T>.Instance.SerializeToBufferWriter(destination, in value);

    /// <summary>
    /// 任意の型を <see cref="IBufferWriter{T}"/> へ書く。書き込み先は参照で受け取るので、構造体の書き込み先でも呼び出し元の変数に結果が残る。
    /// </summary>
    public static void Serialize<T, TBufferWriter>(ref TBufferWriter destination, T value)
        where TBufferWriter : IBufferWriter<byte>
    {
        var writer = new BufferWriterAdapter<TBufferWriter>(ref destination);
        FormatterCache<T>.Instance.WriteRoot(ref writer, in value);
        writer.Flush();
    }

    /// <summary>任意の型をストリームへ書く。</summary>
    public static async ValueTask SerializeAsync<T>(Stream stream, T value, CancellationToken cancellationToken = default)
    {
        byte[] bytes = Serialize(value);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 型を実行時に指定して書く(<typeparamref name="T"/> を <paramref name="type"/> とした <see cref="Serialize{T}(T)"/> と同じバイト列)。
    /// <paramref name="value"/> が null なら型の既定値を書く。型が合わなければ <see cref="InvalidCastException"/>。
    /// </summary>
    public static byte[] Serialize(Type type, object? value) => ObjectBridge.For(type).Serialize(value);

    /// <summary>
    /// 配列を <see cref="SerializeByRef{T}"/> と同じバイト列で書く。<paramref name="pooled"/> が true なら、
    /// 結果は <see cref="ArrayPool{T}"/> から借りた配列にあり、使い終えたら呼び出し側が返す。
    /// 独自に登録した配列のフォーマッタと参照追跡がある型は、今までどおり新しい配列で返す。
    /// </summary>
    internal static ArraySegment<byte> SerializeArrayPooled<T>(T[] items, out bool pooled)
    {
        var formatter = FormatterCache<T[]?>.Instance;
        // 要素の大きさの目安があれば、その分を先に借りて直接書く(収まれば写しなしで返せる)。目安を超えても正しく書ける
        int elementSize = PooledArrayRoot<T>.ElementSizeHint;
        long capacity = elementSize > 0 ? 5 + (long)items.Length * elementSize : 0;
        if (formatter.PreserveReferences || !PooledArrayRoot<T>.IsStandard || capacity > Array.MaxLength)
        {
            pooled = false;
            return SerializeByRef(in items);
        }

        byte[] buffer = capacity > 0 ? ArrayPool<byte>.Shared.Rent((int)capacity) : ThreadBuffer.Rent();
        bool returned = false;
        var writer = new BufferWriter(buffer);
        try
        {
            formatter.WriteTo(ref writer, items);
            int length = writer.BytesWritten;
            pooled = true;
            if (capacity > 0 && writer.FitsInitialBuffer)
            {
                returned = true;
                return new ArraySegment<byte>(buffer, 0, length);
            }
            byte[] result = ArrayPool<byte>.Shared.Rent(length);
            writer.CopyTo(result);
            return new ArraySegment<byte>(result, 0, length);
        }
        finally
        {
            writer.Dispose();
            if (capacity == 0) ThreadBuffer.Return(buffer);
            else if (!returned) ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static class PooledArrayRoot<T>
    {
        /// <summary>配列のフォーマッタが、登録されたものではなく ApexPack が組み立てたものなら true。</summary>
        public static readonly bool IsStandard = Check(FormatterCache<T[]?>.Instance.GetType());

        /// <summary>1 要素を書く大きさの目安。参照を含まない型はメモリ上の大きさ、固定長のメンバーだけのクラスは保存形式の大きさ、ほかは 0。</summary>
        public static readonly int ElementSizeHint = !RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? Unsafe.SizeOf<T>()
            : FormatterResolver.TryGetExactNonNullSize(typeof(T), out int size) ? size : 0;

        private static bool Check(Type type)
        {
            var core = typeof(Serializer).Assembly;
            return type.Assembly == core && type.IsGenericType
                && (type.GetGenericTypeDefinition() != typeof(FormatterAdapter<,>) || type.GetGenericArguments()[1].Assembly == core);
        }
    }

    // ================= deserialize =================

    /// <summary>任意の型を復元する(信頼済み入力)。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes)
    {
        // 固定長型は仮想呼び出しを通さずに読む(条件は Tier1 で定数になる)。参照型は固定長にならないので調べない
        if (typeof(T).IsValueType && RootInfo<T>.FixedSize >= 0)
        {
            if (bytes.Length < RootInfo<T>.FixedSize) SpanReader.ThrowUnexpectedEndOfBuffer();
            if (RootInfo<T>.IsRawLayout) return Unsafe.ReadUnaligned<T>(ref MemoryMarshal.GetReference(bytes));
            if (RootInfo<T>.RawPrefixSize == RootInfo<T>.FixedSize) return Wire.ReadPrefix<T>(in MemoryMarshal.GetReference(bytes), RootInfo<T>.FixedSize);
            // static readonly の中身は正確な型が分かるので、JIT が脱仮想化してインライン展開できる
            return FormatterCache<T>.Instance.ReadFixedRoot(in MemoryMarshal.GetReference(bytes), BitConverter.IsLittleEndian);
        }
        return FormatterCache<T>.Instance.Deserialize(bytes, out _);
    }

    /// <summary>任意の型を復元し、消費したバイト数を返す。</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, out int consumed) => FormatterCache<T>.Instance.Deserialize(bytes, out consumed);

    /// <summary>複数セグメントの入力から復元する。</summary>
    public static T Deserialize<T>(in ReadOnlySequence<byte> bytes)
    {
        if (bytes.IsSingleSegment)
        {
            return Deserialize<T>(bytes.FirstSpan);
        }

        int length = checked((int)bytes.Length);
        if (!typeof(T).IsValueType && TryReadSegmentedArray(typeof(T), bytes, length, out var array, out _))
            return (T)(object)array!;

        byte[] rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            bytes.CopyTo(rented);
            return Deserialize<T>(rented.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// 複数セグメントの入力から、標準のスカラー配列を結果の配列へ直接読む。対象外の型、独自登録、参照追跡、
    /// ビッグエンディアン機では何も読まずに false(呼び出し側が全体を写して読む)。互換層からも使う。
    /// </summary>
    internal static bool TryReadSegmentedArray(Type type, in ReadOnlySequence<byte> bytes, int length, out Array? value, out int consumed)
    {
        if (type == typeof(byte[])) return TryReadSegmentedArray<byte>(bytes, length, out value, out consumed);
        if (type == typeof(int[])) return TryReadSegmentedArray<int>(bytes, length, out value, out consumed);
        if (type == typeof(short[])) return TryReadSegmentedArray<short>(bytes, length, out value, out consumed);
        if (type == typeof(ushort[])) return TryReadSegmentedArray<ushort>(bytes, length, out value, out consumed);
        if (type == typeof(uint[])) return TryReadSegmentedArray<uint>(bytes, length, out value, out consumed);
        if (type == typeof(long[])) return TryReadSegmentedArray<long>(bytes, length, out value, out consumed);
        if (type == typeof(ulong[])) return TryReadSegmentedArray<ulong>(bytes, length, out value, out consumed);
        if (type == typeof(float[])) return TryReadSegmentedArray<float>(bytes, length, out value, out consumed);
        if (type == typeof(double[])) return TryReadSegmentedArray<double>(bytes, length, out value, out consumed);
        value = null;
        consumed = 0;
        return false;
    }

    private static bool TryReadSegmentedArray<TElement>(in ReadOnlySequence<byte> bytes, int length, out Array? value, out int consumed)
        where TElement : unmanaged
    {
        var formatter = FormatterCache<TElement[]?>.Instance;
        if (formatter is RawScalarArrayRootFormatter<TElement> or FormatterAdapter<TElement[]?, ArrayFormatter<TElement, ScalarFormatter<TElement>>>
            && formatter.RootRawArrayElementSize == Unsafe.SizeOf<TElement>())
        {
            value = ReadSegmentedArray<TElement>(bytes, length, out consumed);
            return true;
        }
        value = null;
        consumed = 0;
        return false;
    }

    private static TElement[]? ReadSegmentedArray<TElement>(in ReadOnlySequence<byte> bytes, int length, out int consumed)
        where TElement : unmanaged
    {
        // A CompactUInt occupies at most five bytes, including its discriminator.
        Span<byte> scratch = stackalloc byte[5];
        scoped ReadOnlySpan<byte> prefix = bytes.FirstSpan;
        if (prefix.IsEmpty || (prefix.Length < 5 && prefix[0] > Wire.CompactOneByteMax))
        {
            int available = Math.Min(length, scratch.Length);
            bytes.Slice(0, available).CopyTo(scratch);
            prefix = scratch[..available];
        }
        var reader = new SpanReader(prefix);
        uint header = reader.ReadCompactUInt();
        consumed = reader.Consumed;
        if (header == 0) return null;
        uint count = header - 1;
        if ((ulong)count * (uint)Unsafe.SizeOf<TElement>() > (uint)(length - reader.Consumed))
            ThrowHelper.ThrowInvalidLength((int)Math.Min(count, int.MaxValue));
        if (count == 0) return Array.Empty<TElement>();

        var result = GC.AllocateUninitializedArray<TElement>((int)count);
        var destination = MemoryMarshal.AsBytes(result.AsSpan());
        var body = bytes.Slice(reader.Consumed);
        if (body.Length != destination.Length) body = body.Slice(0, destination.Length);
        body.CopyTo(destination);
        consumed += destination.Length;
        return result;
    }

    /// <summary>ストリームの残りすべてを読んで復元する。</summary>
    public static async ValueTask<T> DeserializeAsync<T>(Stream stream, CancellationToken cancellationToken = default)
    {
        // MemoryStream は残りのバッファから直接読み、読んだ分だけ位置を進める(同じストリームから続けて次の値を読める)
        if (stream is MemoryStream ms && ms.TryGetBuffer(out var segment))
        {
            int position = (int)ms.Position;
            T value = Deserialize<T>(segment.AsSpan(position), out int consumed);
            ms.Position = position + consumed;
            return value;
        }
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return Deserialize<T>(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    /// <summary>型を実行時に指定して復元する(信頼済み入力)。値型は箱詰めして返す。</summary>
    public static object? Deserialize(Type type, ReadOnlySpan<byte> bytes) => ObjectBridge.For(type).Deserialize(bytes, out _);

    /// <summary>型を実行時に指定して復元し、消費したバイト数を返す。</summary>
    public static object? Deserialize(Type type, ReadOnlySpan<byte> bytes, out int consumed) => ObjectBridge.For(type).Deserialize(bytes, out consumed);

    /// <summary>信頼できない入力を上限付きで復元する(再帰爆弾・増幅攻撃・<see cref="Type"/> 名の無断解決を拒否)。</summary>
    public static T DeserializeSafe<T>(ReadOnlySpan<byte> bytes, in SecurityOptions options)
        => FormatterCache<T>.Instance.DeserializeSafe(bytes, in options, typeResolver: null);

    /// <summary>呼び出し単位の設定で復元する。</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes, SerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Security is { } security)
        {
            return FormatterCache<T>.Instance.DeserializeSafe(bytes, in security, options.TypeResolver);
        }
        if (options.TypeResolver is { } resolver)
        {
            return FormatterCache<T>.Instance.DeserializeResolving(bytes, resolver);
        }
        return Deserialize<T>(bytes);
    }

    // ================= reference tracking =================

    /// <summary>循環参照と共有インスタンスを保ったまま書く。</summary>
    public static byte[] SerializeWithReferences<T>(scoped in T value) where T : ISerializePackable<T>
        => SerializeWithReferencesCore(in value);

    private static byte[] SerializeWithReferencesCore<T>(scoped in T value) where T : ISerializePackable<T>
    {
        var buffer = ThreadBuffer.Rent();
        var writer = new BufferWriter(buffer);
        var tracker = new ActiveReferenceTracker();
        try
        {
            T.SerializeWithTracker(ref writer, in value, ref tracker);
            return writer.ToArray();
        }
        finally
        {
            tracker.Dispose();
            writer.Dispose();
            ThreadBuffer.Return(buffer);
        }
    }

    /// <summary><see cref="SerializeWithReferences{T}"/> の出力を復元する。</summary>
    public static T DeserializeWithReferences<T>(ReadOnlySpan<byte> bytes) where T : ISerializePackable<T>
    {
        var reader = new SpanReader(bytes);
        var tracker = new ActiveReferenceTracker();
        var guard = new TrustedSecurityGuard();
        try
        {
            T.DeserializeGuarded(ref reader, out var value, ref tracker, ref guard);
            return value;
        }
        finally
        {
            tracker.Dispose();
        }
    }

    // ================= arrays =================

    /// <summary>[Packable] 型の配列を書く(要素は null 可)。</summary>
    public static byte[] SerializeArray<T>(T[]? items) where T : ISerializePackable<T>
    {
        var buffer = ThreadBuffer.Rent();
        var writer = new BufferWriter(buffer);
        try
        {
            var tracker = new NullReferenceTracker();
            ArrayFormatter<T, PackableFormatter<T>>.Write(ref writer, in items, ref tracker);
            return writer.ToArray();
        }
        finally
        {
            writer.Dispose();
            ThreadBuffer.Return(buffer);
        }
    }

    /// <summary><see cref="SerializeArray{T}"/> の出力を復元する。</summary>
    public static T[]? DeserializeArray<T>(ReadOnlySpan<byte> bytes) where T : ISerializePackable<T>
    {
        var reader = new SpanReader(bytes);
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, PackableFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }

    /// <summary>スカラー要素の配列を書く(LE 機では一括コピー)。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] SerializeUnmanagedArray<T>(T[]? items) where T : unmanaged
    {
        if (items is null) return new byte[] { 0 };

#if NET9_0
        const int firstMediumLength = (int)Wire.CompactOneByteMax;
        const int lastMediumLength = ushort.MaxValue - 1;
        if (BitConverter.IsLittleEndian && Unsafe.SizeOf<T>() == 12 && Wire.SizeOf<T>() == 12
            && ScalarFormatter<T>.IsRawLayout && items.Length is >= firstMediumLength and <= lastMediumLength)
            return SerializeMediumRaw12Array(items);
#endif
#if NET10_0_OR_GREATER
        int elementSize = Wire.SizeOf<T>();
        int body = checked(items.Length * elementSize);
#else
        int body = checked(items.Length * Wire.SizeOf<T>());
#endif
        int count = items.Length;
        uint header = (uint)count + 1;
        int headerSize = header <= Wire.CompactOneByteMax ? 1 : header <= ushort.MaxValue ? 3 : 5;
        var result = GC.AllocateUninitializedArray<byte>(checked(headerSize + body));
        ref byte dest = ref MemoryMarshal.GetArrayDataReference(result);
        if (headerSize == 1)
        {
            dest = (byte)header;
        }
        else if (headerSize == 3)
        {
            dest = 0xFD;
            Wire.WriteUInt16(ref Unsafe.Add(ref dest, 1), (ushort)header, BitConverter.IsLittleEndian);
        }
        else
        {
            Wire.WriteCompact(ref dest, header, BitConverter.IsLittleEndian);
        }
#if NET10_0_OR_GREATER
        if (BitConverter.IsLittleEndian && ScalarFormatter<T>.IsRawLayout && elementSize == Unsafe.SizeOf<T>())
        {
            if (body != 0)
            {
                ref byte output = ref Unsafe.Add(ref dest, headerSize);
                ref byte source = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
                if (body >= 4096)
                {
                    MemoryMarshal.CreateReadOnlySpan(ref source, body)
                        .CopyTo(MemoryMarshal.CreateSpan(ref output, body));
                }
                else
                {
                    Unsafe.CopyBlockUnaligned(ref output, ref source, (uint)body);
                }
            }
            return result;
        }
#endif
        var writer = new SpanWriter(result.AsSpan(headerSize));
        var tracker = new NullReferenceTracker();
        Sequence.WriteElements<SpanWriter, NullReferenceTracker, T, ScalarFormatter<T>>(ref writer, items, ref tracker);
        return result;
    }

#if NET9_0
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] SerializeMediumRaw12Array(Array items)
    {
        const int headerSize = 3;
        int count = items.Length;
        int bodySize = count * 12;
        var result = GC.AllocateUninitializedArray<byte>(headerSize + bodySize);
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(result);
        destination = 0xFD;
        Wire.WriteUInt16(ref Unsafe.Add(ref destination, 1), (ushort)(count + 1), le: true);
        ref byte output = ref Unsafe.Add(ref destination, headerSize);
        ref byte source = ref MemoryMarshal.GetArrayDataReference(items);
        if (bodySize >= 64 * 1024)
        {
            MemoryMarshal.CreateReadOnlySpan(ref source, bodySize)
                .CopyTo(MemoryMarshal.CreateSpan(ref output, bodySize));
        }
        else
        {
            Unsafe.CopyBlockUnaligned(ref output, ref source, (uint)bodySize);
        }
        return result;
    }
#endif

    /// <summary><see cref="SerializeUnmanagedArray{T}(T[])"/> の出力を復元する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[]? DeserializeUnmanagedArray<T>(ReadOnlySpan<byte> bytes) where T : unmanaged
    {
        var reader = new SpanReader(bytes);
#if NET9_0 || NET10_0
        if (BitConverter.IsLittleEndian && Unsafe.SizeOf<T>() == 12 && ScalarFormatter<T>.FixedSize == 12
            && ScalarFormatter<T>.IsRawLayout)
        {
            if (!reader.TryReadMediumCollectionBody(12, out int count, out var body))
                return ReadUnmanagedArrayFallback<T>(ref reader);

            var result = GC.AllocateUninitializedArray<T>(count);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), (uint)body.Length);
            return result;
        }
#elif NET11_0_OR_GREATER
        if (bytes.Length >= 64 * 1024 + 3 && BitConverter.IsLittleEndian
            && Unsafe.SizeOf<T>() == 12 && ScalarFormatter<T>.FixedSize == 12 && ScalarFormatter<T>.IsRawLayout
            && reader.TryReadMediumCollectionBody(12, out int count, out var body))
        {
            var result = GC.AllocateUninitializedArray<T>(count);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(result));
            Unsafe.CopyBlockUnaligned(ref destination, ref MemoryMarshal.GetReference(body), (uint)body.Length);
            return result;
        }
#endif
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, ScalarFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }

#if NET9_0 || NET10_0
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T[]? ReadUnmanagedArrayFallback<T>(ref SpanReader reader) where T : unmanaged
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ArrayFormatter<T, ScalarFormatter<T>>.Read(ref reader, ref tracker, ref guard);
    }
#endif
}
