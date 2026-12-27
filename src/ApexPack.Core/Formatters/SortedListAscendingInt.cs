using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ApexPack.Buffers;

namespace ApexPack;

internal static class SortedListAscendingInt
{
    private const int PairBytes = sizeof(ulong);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedList<int, int>? TryReadIntPairs(ref SpanReader reader, int count)
    {
        if (count <= 0 || SortedListAccessor<int, int>.CreateWithArrays is not { } create
            || SortedListAccessor<int, int>.CommitSize is not { } commit)
            return null;

        int bodyBytes = checked(count * PairBytes);
        ref readonly byte body = ref reader.GetSpanReference(bodyBytes);
        var (list, keys, values) = create(count);
        int previous = 0;
        int i = 0;
        if (Sse2.IsSupported && count >= 4)
        {
            ref int pairs = ref Unsafe.As<byte, int>(ref Unsafe.AsRef(in body));
            ref int keyDestination = ref MemoryMarshal.GetArrayDataReference(keys);
            ref int valueDestination = ref MemoryMarshal.GetArrayDataReference(values);
            int vectorLimit = count & ~3;
            for (; i < vectorLimit; i += 4)
            {
                var first = Vector128.LoadUnsafe(ref pairs, (nuint)(i * 2));
                var second = Vector128.LoadUnsafe(ref pairs, (nuint)(i * 2 + 4));
                var keyBlock = Sse.Shuffle(first.AsSingle(), second.AsSingle(), 0x88).AsInt32();
                var valueBlock = Sse.Shuffle(first.AsSingle(), second.AsSingle(), 0xDD).AsInt32();
                var predecessors = Sse2.Or(Sse2.ShiftLeftLogical128BitLane(keyBlock.AsByte(), 4).AsInt32(),
                    Vector128.CreateScalar(previous));
                // The first key has no predecessor, including when it is int.MinValue.
                int required = i == 0 ? 0xFFF0 : 0xFFFF;
                if ((Sse2.MoveMask(Sse2.CompareGreaterThan(keyBlock, predecessors).AsByte()) & required) != required)
                    return FinishNonAscendingIntPairs(ref reader, list, commit, in body, i, count);
                keyBlock.StoreUnsafe(ref keyDestination, (nuint)i);
                valueBlock.StoreUnsafe(ref valueDestination, (nuint)i);
                previous = keyBlock.GetElement(3);
            }
        }
        for (; i < count; i++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(in Unsafe.Add(ref Unsafe.AsRef(in body), i * PairBytes));
            int key = unchecked((int)pair);
            if (i > 0 && key <= previous)
                return FinishNonAscendingIntPairs(ref reader, list, commit, in body, i, count);
            Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(keys), i) = key;
            Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(values), i) = unchecked((int)(pair >> 32));
            previous = key;
        }
        commit(list, count);
        reader.Advance(bodyBytes);
        return list;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SortedList<int, int> FinishNonAscendingIntPairs(
        ref SpanReader reader,
        SortedList<int, int> list,
        Action<SortedList<int, int>, int> commit,
        ref readonly byte body,
        int committedCount,
        int totalCount)
    {
        commit(list, committedCount);
        for (int j = committedCount; j < totalCount; j++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(in Unsafe.Add(ref Unsafe.AsRef(in body), j * PairBytes));
            int key = unchecked((int)pair);
            int val = unchecked((int)(pair >> 32));
            if (!list.TryAdd(key, val))
            {
                reader.Advance((j + 1) * PairBytes);
                list.Add(key, val);
            }
        }
        reader.Advance(totalCount * PairBytes);
        return list;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedList<int, TValue>? TryReadIntKeyReferenceValues<TValue>(ref SpanReader reader, int count)
    {
        if (count <= 0 || SortedListAccessor<int, TValue>.CreateWithArrays is not { } create
            || SortedListAccessor<int, TValue>.CommitSize is not { } commit)
            return null;

        var (list, keys, values) = create(count);
        var valueFormatter = FormatterCache<TValue>.Instance;
        ref int keyDest = ref MemoryMarshal.GetArrayDataReference(keys);
        ref TValue valDest = ref MemoryMarshal.GetArrayDataReference(values);
        int previous = 0;
        for (int i = 0; i < count; i++)
        {
            int key = Wire.Read<int>(in reader.GetSpanRef(sizeof(int)), true);
            TValue val = valueFormatter.ReadFrom(ref reader);
            if (i > 0 && key <= previous)
            {
                commit(list, i);
                list.Add(key, val);
                for (int j = i + 1; j < count; j++)
                {
                    int nextKey = Wire.Read<int>(in reader.GetSpanRef(sizeof(int)), true);
                    TValue nextVal = valueFormatter.ReadFrom(ref reader);
                    list.Add(nextKey, nextVal);
                }
                return list;
            }
            Unsafe.Add(ref keyDest, i) = key;
            Unsafe.Add(ref valDest, i) = val;
            previous = key;
        }
        commit(list, count);
        return list;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryWriteIntPairs(SortedList<int, int> list, ref byte body, int count)
    {
        if (SortedListAccessor<int, int>.GetArrays is not { } getArrays)
            return false;

        var (keys, values, size) = getArrays(list);
        if (size != count || keys.Length < count || values.Length < count)
            return false;

        // The backing arrays already follow the list's comparer order.
        ref int keySource = ref MemoryMarshal.GetArrayDataReference(keys);
        ref int valueSource = ref MemoryMarshal.GetArrayDataReference(values);
        ref int output = ref Unsafe.As<byte, int>(ref body);
        int i = 0;
        if (Sse2.IsSupported && count >= 4)
        {
            int vectorLimit = count & ~3;
            for (; i < vectorLimit; i += 4)
            {
                var keyBlock = Vector128.LoadUnsafe(ref keySource, (nuint)i);
                var valueBlock = Vector128.LoadUnsafe(ref valueSource, (nuint)i);
                Sse2.UnpackLow(keyBlock, valueBlock).StoreUnsafe(ref output, (nuint)(i * 2));
                Sse2.UnpackHigh(keyBlock, valueBlock).StoreUnsafe(ref output, (nuint)(i * 2 + 4));
            }
        }
        for (; i < count; i++)
        {
            uint low = (uint)Unsafe.Add(ref keySource, i);
            ulong high = (uint)Unsafe.Add(ref valueSource, i);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref body, i * PairBytes), low | (high << 32));
        }
        if (list.Count != count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteBackingArrays<TKey, TValue, FK, FV, TWriter, TTracker>(
        ref TWriter writer, SortedList<TKey, TValue> list, int count, ref TTracker tracker)
        where TKey : notnull
        where FK : IFormatter<TKey>
        where FV : IFormatter<TValue>
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        // 書くと値が変わり得る型は、内部の配列を直接渡さない(呼び出し側が要素を写してから書く)
        if (ChangesSourceOnWrite<TKey, FK>.Value || ChangesSourceOnWrite<TValue, FV>.Value
            || SortedListAccessor<TKey, TValue>.GetArrays is not { } getArrays)
            return false;

        var (keys, values, size) = getArrays(list);
        if (size != count || keys.Length < count || values.Length < count)
            return false;

        ref TKey keySource = ref MemoryMarshal.GetArrayDataReference(keys);
        ref TValue valueSource = ref MemoryMarshal.GetArrayDataReference(values);

        if (!typeof(TValue).IsValueType && FV.ReadsLikeRoot && typeof(TTracker) == typeof(NullReferenceTracker))
        {
            var valueFormatter = FormatterCache<TValue>.Instance;
            if (typeof(TWriter) == typeof(BufferWriter))
            {
                ref var bw = ref Unsafe.As<TWriter, BufferWriter>(ref writer);
                for (int i = 0; i < count; i++)
                {
                    FK.Write(ref writer, in Unsafe.Add(ref keySource, i), ref tracker);
                    valueFormatter.WriteTo(ref bw, in Unsafe.Add(ref valueSource, i));
                }
                if (list.Count != count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
                return true;
            }
            if (typeof(TWriter) == typeof(SpanWriter))
            {
                ref var sw = ref Unsafe.As<TWriter, SpanWriter>(ref writer);
                for (int i = 0; i < count; i++)
                {
                    FK.Write(ref writer, in Unsafe.Add(ref keySource, i), ref tracker);
                    valueFormatter.WriteTo(ref sw, in Unsafe.Add(ref valueSource, i));
                }
                if (list.Count != count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
                return true;
            }
        }

        for (int i = 0; i < count; i++)
        {
            FK.Write(ref writer, in Unsafe.Add(ref keySource, i), ref tracker);
            FV.Write(ref writer, in Unsafe.Add(ref valueSource, i), ref tracker);
        }
        if (list.Count != count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
        return true;
    }

    private static class SortedListAccessor<TKey, TValue> where TKey : notnull
    {
        internal static readonly Func<int, (SortedList<TKey, TValue> List, TKey[] Keys, TValue[] Values)>? CreateWithArrays;
        internal static readonly Func<SortedList<TKey, TValue>, (TKey[] Keys, TValue[] Values, int Size)>? GetArrays;
        internal static readonly Action<SortedList<TKey, TValue>, int>? CommitSize;

        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The isolated fast path checks RuntimeFeature.IsDynamicCodeSupported and the required runtime members.")]
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Missing runtime members disable the isolated fast path.")]
        static SortedListAccessor()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
                return;

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type listType = typeof(SortedList<TKey, TValue>);
            var keysField = listType.GetField("keys", instance);
            var valuesField = listType.GetField("values", instance);
            var sizeField = listType.GetField("_size", instance);
            var versionField = listType.GetField("version", instance);
            var ctor = listType.GetConstructor([typeof(int)]);
            if (ctor is null || keysField?.FieldType != typeof(TKey[]) || valuesField?.FieldType != typeof(TValue[])
                || sizeField?.FieldType != typeof(int) || versionField?.FieldType != typeof(int))
                return;

            // CreateWithArrays(int capacity) -> (SortedList, keys, values)
            var createRetType = typeof((SortedList<TKey, TValue>, TKey[], TValue[]));
            var createTupleCtor = createRetType.GetConstructor([listType, typeof(TKey[]), typeof(TValue[])])!;
            var createDm = new DynamicMethod("ApexCreateSortedListWithArrays", createRetType, [typeof(int)], listType.Module, true);
            {
                var il = createDm.GetILGenerator();
                var listLocal = il.DeclareLocal(listType);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Newobj, ctor);
                il.Emit(OpCodes.Stloc, listLocal);
                il.Emit(OpCodes.Ldloc, listLocal);
                il.Emit(OpCodes.Ldloc, listLocal);
                il.Emit(OpCodes.Ldfld, keysField);
                il.Emit(OpCodes.Ldloc, listLocal);
                il.Emit(OpCodes.Ldfld, valuesField);
                il.Emit(OpCodes.Newobj, createTupleCtor);
                il.Emit(OpCodes.Ret);
            }
            CreateWithArrays = (Func<int, (SortedList<TKey, TValue>, TKey[], TValue[])>)createDm.CreateDelegate(
                typeof(Func<int, (SortedList<TKey, TValue>, TKey[], TValue[])>));

            // GetArrays(SortedList) -> (keys, values, _size)
            var getRetType = typeof((TKey[], TValue[], int));
            var getTupleCtor = getRetType.GetConstructor([typeof(TKey[]), typeof(TValue[]), typeof(int)])!;
            var getDm = new DynamicMethod("ApexGetSortedListArrays", getRetType, [listType], listType.Module, true);
            {
                var il = getDm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, keysField);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, valuesField);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, sizeField);
                il.Emit(OpCodes.Newobj, getTupleCtor);
                il.Emit(OpCodes.Ret);
            }
            GetArrays = (Func<SortedList<TKey, TValue>, (TKey[], TValue[], int)>)getDm.CreateDelegate(
                typeof(Func<SortedList<TKey, TValue>, (TKey[], TValue[], int)>));

            // CommitSize(SortedList, int size)
            var commitDm = new DynamicMethod("ApexCommitSortedListSize", typeof(void), [listType, typeof(int)], listType.Module, true);
            {
                var il = commitDm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Stfld, sizeField);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Stfld, versionField);
                il.Emit(OpCodes.Ret);
            }
            CommitSize = (Action<SortedList<TKey, TValue>, int>)commitDm.CreateDelegate(
                typeof(Action<SortedList<TKey, TValue>, int>));
        }
    }
}
