using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using ApexPack.Buffers;

namespace ApexPack;

// 隔離試作。1,024件だけを対象にし、CoreCLRの木構築ヘルパーがある場合に使う。
internal static class SortedDictionaryAscending
{
    internal const int TargetCount = 1024;
    private const int PairBytes = sizeof(ulong);
    private const int BodyBytes = TargetCount * PairBytes;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedDictionary<TKey, TValue>? TryRead<TKey, TValue, FK, FV>(ref ApexSpanReader reader)
        where TKey : notnull
        where FK : IApexFormatter<TKey>
        where FV : IApexFormatter<TValue>
    {
        if (typeof(TValue) == typeof(int) && typeof(FV) == typeof(ScalarFormatter<int>))
        {
            if (IntTree.Create is null) return null;
            ref readonly byte body = ref reader.GetSpanReference(BodyBytes);
            var integers = TryBuildInt(in body);
            if (integers is null) return null;
            reader.Advance(BodyBytes);
            return Unsafe.As<SortedDictionary<int, int>, SortedDictionary<TKey, TValue>>(ref integers);
        }

        if (typeof(TValue).IsValueType || !FV.ReadsLikeRoot || Tree<TKey, TValue>.Create is not { } build)
            return null;

        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        var pairs = new KeyValuePair<TKey, TValue>[TargetCount];
        int previous = 0;
        for (int i = 0; i < pairs.Length; i++)
        {
            TKey key = FK.Read(ref reader, ref tracker, ref guard);
            TValue value = FV.Read(ref reader, ref tracker, ref guard);
            int current = Unsafe.As<TKey, int>(ref key);
            if (i > 0 && current <= previous)
            {
                // 値を読んだ位置でAddに戻す。値のコールバックや重複キーの発生順を変えない。
                var dictionary = build(pairs, i);
                dictionary.Add(key, value);
                for (int j = i + 1; j < pairs.Length; j++)
                {
                    TKey nextKey = FK.Read(ref reader, ref tracker, ref guard);
                    TValue nextValue = FV.Read(ref reader, ref tracker, ref guard);
                    dictionary.Add(nextKey, nextValue);
                }
                return dictionary;
            }
            pairs[i] = new(key, value);
            previous = current;
        }
        return build(pairs, pairs.Length);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedDictionary<int, int>? TryBuildInt(ref readonly byte body)
    {
        if (IntTree.Create is not { } build) return null;
        var pairs = new KeyValuePair<int, int>[TargetCount];
        int previous = 0;
        for (int i = 0; i < pairs.Length; i++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(in Unsafe.Add(ref Unsafe.AsRef(in body), i * PairBytes));
            int key = unchecked((int)pair);
            if (i > 0 && key <= previous) return null;
            pairs[i] = new(key, unchecked((int)(pair >> 32)));
            previous = key;
        }
        return build(pairs, pairs.Length);
    }

    private static class IntTree
    {
        internal static readonly Func<KeyValuePair<int, int>[], int, SortedDictionary<int, int>>? Create =
            Tree<int, int>.Create;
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
}
