using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using ApexPack.Buffers;

namespace ApexPack;

// 件数と型が対象条件に一致し、CoreCLRの木構築ヘルパーがある場合に使う。
internal static class SortedDictionaryAscending
{
    private const int PairBytes = sizeof(ulong);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedDictionary<TKey, TValue>? TryRead<TKey, TValue, FK, FV>(ref ApexSpanReader reader, int count)
        where TKey : notnull
        where FK : IApexFormatter<TKey>
        where FV : IApexFormatter<TValue>
    {
        if (count <= 0) return null;

        if (typeof(TValue) == typeof(int) && typeof(FV) == typeof(ScalarFormatter<int>))
        {
            if (typeof(TKey) == typeof(sbyte))
            {
                if (Tree<sbyte, int>.Create is not { } buildSigned) return null;
                int size = checked(count * 5);
                ref readonly byte bytes = ref reader.GetSpanReference(size);
                var pool = ArrayPool<KeyValuePair<sbyte, int>>.Shared;
                var signedPairs = pool.Rent(count);
                try
                {
                    if (!TryReadSignedPairs(in bytes, signedPairs, count)) return null;
                    var result = buildSigned(signedPairs, count);
                    reader.Advance(size);
                    return Unsafe.As<SortedDictionary<sbyte, int>, SortedDictionary<TKey, TValue>>(ref result);
                }
                finally
                {
                    pool.Return(signedPairs);
                }
            }
            if (typeof(TKey) == typeof(int))
            {
                if (Tree<int, int>.Create is null) return null;
                int byteCount = checked(count * PairBytes);
                ref readonly byte body = ref reader.GetSpanReference(byteCount);
                var integers = TryBuildInt(in body, count);
                if (integers is null) return null;
                reader.Advance(byteCount);
                return Unsafe.As<SortedDictionary<int, int>, SortedDictionary<TKey, TValue>>(ref integers);
            }
            return null;
        }

        if (typeof(TKey) != typeof(int) || typeof(TValue).IsValueType || !FV.ReadsLikeRoot
            || Tree<TKey, TValue>.Create is not { } build)
            return null;

        var valueFormatter = ApexFormatterCache<TValue>.Instance;
        var poolRef = ArrayPool<KeyValuePair<TKey, TValue>>.Shared;
        var pairs = poolRef.Rent(count);
        try
        {
            int previous = 0;
            for (int i = 0; i < count; i++)
            {
                int current = ApexWire.Read<int>(in reader.GetSpanRef(sizeof(int)), true);
                TValue value = valueFormatter.ReadFrom(ref reader);
                TKey key = Unsafe.As<int, TKey>(ref current);
                if (i > 0 && current <= previous)
                {
                    // 値を読んだ位置でAddに戻す。値のコールバックや重複キーの発生順を変えない。
                    var dictionary = build(pairs, i);
                    dictionary.Add(key, value);
                    for (int j = i + 1; j < count; j++)
                    {
                        int nextInt = ApexWire.Read<int>(in reader.GetSpanRef(sizeof(int)), true);
                        TValue nextValue = valueFormatter.ReadFrom(ref reader);
                        dictionary.Add(Unsafe.As<int, TKey>(ref nextInt), nextValue);
                    }
                    return dictionary;
                }
                pairs[i] = new(key, value);
                previous = current;
            }
            return build(pairs, count);
        }
        finally
        {
            poolRef.Return(pairs, clearArray: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedDictionary<int, int>? TryBuildInt(ref readonly byte body, int count)
        => TryBuildIntCore(in body, count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SortedDictionary<int, int>? TryBuildIntCore(ref readonly byte body, int count)
    {
        if (Tree<int, int>.Create is not { } build) return null;
        var pool = ArrayPool<KeyValuePair<int, int>>.Shared;
        var pairs = pool.Rent(count);
        try
        {
            return TryFillIntPairs(in body, pairs, count) ? build(pairs, count) : null;
        }
        finally
        {
            pool.Return(pairs);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryFillIntPairs(ref readonly byte body, KeyValuePair<int, int>[] pairs, int count)
    {
        int previous = 0;
        for (int i = 0; i < count; i++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(in Unsafe.Add(ref Unsafe.AsRef(in body), i * PairBytes));
            int key = unchecked((int)pair);
            if (i > 0 && key <= previous) return false;
            pairs[i] = new(key, unchecked((int)(pair >> 32)));
            previous = key;
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadSignedPairs(ref readonly byte body, KeyValuePair<sbyte, int>[] pairs, int count)
    {
        sbyte previous = 0;
        for (int i = 0; i < count; i++)
        {
            ref readonly byte first = ref Unsafe.Add(ref Unsafe.AsRef(in body), i * 5);
            sbyte key = unchecked((sbyte)first);
            if (i > 0 && key <= previous) return false;
            int value = Unsafe.ReadUnaligned<int>(in Unsafe.Add(ref Unsafe.AsRef(in first), 1));
            pairs[i] = new(key, value);
            previous = key;
        }
        return true;
    }

    private static class Tree<TKey, TValue> where TKey : notnull
    {
        internal static readonly Func<KeyValuePair<TKey, TValue>[], int, SortedDictionary<TKey, TValue>>? Create = Bind();

        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The isolated fast path checks RuntimeFeature.IsDynamicCodeSupported and the required runtime members.")]
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Missing runtime members disable the isolated fast path.")]
        private static Func<KeyValuePair<TKey, TValue>[], int, SortedDictionary<TKey, TValue>>? Bind()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled) return null;

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type dictionary = typeof(SortedDictionary<TKey, TValue>);
            Type pairs = typeof(KeyValuePair<TKey, TValue>[]);
            Type tree = typeof(SortedSet<KeyValuePair<TKey, TValue>>);
            var set = dictionary.GetField("_set", instance);
            var root = tree.GetField("root", instance);
            var count = tree.GetField("count", instance);
            var version = tree.GetField("version", instance);
            if (set is null || root is null || count?.FieldType != typeof(int) || version?.FieldType != typeof(int)
                || !tree.IsAssignableFrom(set.FieldType))
                return null;
            var build = tree.GetMethod("ConstructRootFromSortedArray", BindingFlags.Static | BindingFlags.NonPublic,
                binder: null, types: [pairs, typeof(int), typeof(int), root.FieldType], modifiers: null);
            if (build?.ReturnType != root.FieldType) return null;

            var constructor = dictionary.GetConstructor(Type.EmptyTypes)!;
            var method = new DynamicMethod("ApexBuildAscendingSortedDictionary", dictionary, [pairs, typeof(int)], dictionary.Module, true);
            ILGenerator il = method.GetILGenerator();
            var result = il.DeclareLocal(dictionary);
            var setLocal = il.DeclareLocal(set.FieldType);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Stloc, result);
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ldfld, set);
            il.Emit(OpCodes.Stloc, setLocal);

            il.Emit(OpCodes.Ldloc, setLocal);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Sub);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, build);
            il.Emit(OpCodes.Stfld, root);

            il.Emit(OpCodes.Ldloc, setLocal);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, count);
            il.Emit(OpCodes.Ldloc, setLocal);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, version);
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);

            return (Func<KeyValuePair<TKey, TValue>[], int, SortedDictionary<TKey, TValue>>)method.CreateDelegate(
                typeof(Func<KeyValuePair<TKey, TValue>[], int, SortedDictionary<TKey, TValue>>));
        }
    }

    internal static unsafe bool TryWriteInt(SortedDictionary<int, int> dictionary, ref byte body, int count)
    {
        if (IntTreeWriter.Write is not { } write) return false;
        fixed (byte* ptr = &body)
        {
            int written = write(dictionary, (nint)ptr, count);
            if (written != count)
                throw new InvalidOperationException("The dictionary changed while it was being serialized.");
        }
        return true;
    }

    private static class IntTreeWriter
    {
        internal static readonly Func<SortedDictionary<int, int>, nint, int, int>? Write = Bind();

        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The isolated fast path checks RuntimeFeature.IsDynamicCodeSupported and the required runtime members.")]
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Missing runtime members disable the isolated fast path.")]
        [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Missing runtime members disable the isolated fast path.")]
        private static Func<SortedDictionary<int, int>, nint, int, int>? Bind()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled) return null;
            if (!BitConverter.IsLittleEndian) return null;
            if (Unsafe.SizeOf<KeyValuePair<int, int>>() != sizeof(ulong)) return null;
            var probe = new KeyValuePair<int, int>(0x01020304, 0x05060708);
            if (Unsafe.As<KeyValuePair<int, int>, ulong>(ref probe) != 0x0506070801020304UL) return null;

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            Type dictType = typeof(SortedDictionary<int, int>);
            Type treeType = typeof(SortedSet<KeyValuePair<int, int>>);
            var setField = dictType.GetField("_set", instance);
            var rootField = treeType.GetField("root", instance);
            var versionField = treeType.GetField("version", instance);
            if (setField is null || rootField is null || versionField?.FieldType != typeof(int)
                || !treeType.IsAssignableFrom(setField.FieldType))
                return null;

            Type nodeType = rootField.FieldType;
            var leftGetter = nodeType.GetProperty("Left", instance)?.GetGetMethod(nonPublic: true);
            var rightGetter = nodeType.GetProperty("Right", instance)?.GetGetMethod(nonPublic: true);
            var itemGetter = nodeType.GetProperty("Item", instance)?.GetGetMethod(nonPublic: true);
            var leftField = leftGetter is null ? nodeType.GetField("Left", instance) : null;
            var rightField = rightGetter is null ? nodeType.GetField("Right", instance) : null;
            var itemField = itemGetter is null ? nodeType.GetField("Item", instance) : null;

            if ((leftGetter is null && leftField is null)
                || (rightGetter is null && rightField is null)
                || (itemGetter is null && itemField is null))
                return null;

            // Helper recursive walker: nint Walk(Node? node, nint cursor, nint end)
            var walk = new DynamicMethod("ApexWalkSortedIntTree", typeof(nint), [nodeType, typeof(nint), typeof(nint)], dictType.Module, true);
            {
                var il = walk.GetILGenerator();
                var loop = il.DefineLabel();
                var done = il.DefineLabel();
                var ok = il.DefineLabel();
                var leftLocal = il.DeclareLocal(nodeType);

                il.MarkLabel(loop);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Brfalse, done);

                // left = node.Left
                il.Emit(OpCodes.Ldarg_0);
                if (leftGetter is not null) il.Emit(OpCodes.Callvirt, leftGetter);
                else il.Emit(OpCodes.Ldfld, leftField!);
                il.Emit(OpCodes.Stloc, leftLocal);

                // if (left != null) cursor = Walk(left, cursor, end);
                var afterLeft = il.DefineLabel();
                il.Emit(OpCodes.Ldloc, leftLocal);
                il.Emit(OpCodes.Brfalse, afterLeft);
                il.Emit(OpCodes.Ldloc, leftLocal);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Call, walk);
                il.Emit(OpCodes.Starg_S, (byte)1);
                il.MarkLabel(afterLeft);

                // if (cursor >= end) return -1;
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Blt_Un_S, ok);
                il.Emit(OpCodes.Ldc_I4_M1);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Ret);

                il.MarkLabel(ok);
                // *(KeyValuePair<int, int>*)cursor = node.Item;
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_0);
                if (itemGetter is not null) il.Emit(OpCodes.Callvirt, itemGetter);
                else il.Emit(OpCodes.Ldfld, itemField!);
                il.Emit(OpCodes.Unaligned, (byte)1);
                il.Emit(OpCodes.Stobj, typeof(KeyValuePair<int, int>));

                // cursor += 8;
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldc_I4_8);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Starg_S, (byte)1);

                // node = node.Right; goto loop;
                il.Emit(OpCodes.Ldarg_0);
                if (rightGetter is not null) il.Emit(OpCodes.Callvirt, rightGetter);
                else il.Emit(OpCodes.Ldfld, rightField!);
                il.Emit(OpCodes.Starg_S, (byte)0);
                il.Emit(OpCodes.Br, loop);

                il.MarkLabel(done);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ret);
            }

            // Entry: int Write(SortedDictionary<int, int> dict, nint start, int count)
            var entry = new DynamicMethod("ApexWriteSortedIntDict", typeof(int), [dictType, typeof(nint), typeof(int)], dictType.Module, true);
            {
                var il = entry.GetILGenerator();
                var setLocal = il.DeclareLocal(setField.FieldType);
                var versionBefore = il.DeclareLocal(typeof(int));
                var endPtr = il.DeclareLocal(typeof(nint));
                var resultPtr = il.DeclareLocal(typeof(nint));
                var mismatch = il.DefineLabel();

                // set = dict._set; versionBefore = set.version;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, setField);
                il.Emit(OpCodes.Stloc, setLocal);
                il.Emit(OpCodes.Ldloc, setLocal);
                il.Emit(OpCodes.Ldfld, versionField);
                il.Emit(OpCodes.Stloc, versionBefore);

                // endPtr = start + (nint)count * 8;
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Ldc_I4_3);
                il.Emit(OpCodes.Shl);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Stloc, endPtr);

                // resultPtr = Walk(set.root, start, endPtr);
                il.Emit(OpCodes.Ldloc, setLocal);
                il.Emit(OpCodes.Ldfld, rootField);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldloc, endPtr);
                il.Emit(OpCodes.Call, walk);
                il.Emit(OpCodes.Stloc, resultPtr);

                // if (resultPtr == -1 || set.version != versionBefore) return -1;
                il.Emit(OpCodes.Ldloc, resultPtr);
                il.Emit(OpCodes.Ldc_I4_M1);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Beq_S, mismatch);
                il.Emit(OpCodes.Ldloc, setLocal);
                il.Emit(OpCodes.Ldfld, versionField);
                il.Emit(OpCodes.Ldloc, versionBefore);
                il.Emit(OpCodes.Bne_Un_S, mismatch);

                // return (int)((resultPtr - start) >> 3);
                il.Emit(OpCodes.Ldloc, resultPtr);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Sub);
                il.Emit(OpCodes.Ldc_I4_3);
                il.Emit(OpCodes.Shr_Un);
                il.Emit(OpCodes.Conv_I4);
                il.Emit(OpCodes.Ret);

                il.MarkLabel(mismatch);
                il.Emit(OpCodes.Ldc_I4_M1);
                il.Emit(OpCodes.Ret);
            }

            return (Func<SortedDictionary<int, int>, nint, int, int>)entry.CreateDelegate(
                typeof(Func<SortedDictionary<int, int>, nint, int, int>));
        }
    }
}
