using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ApexPack;

/// <summary>
/// 空の Dictionary&lt;int, int&gt; の内部配列へ、連続した (キー, 値) を直接並べる。1 件ごとの追加呼び出しを省くため。
/// </summary>
/// <remarks>
/// .NET の非公開の構造に依存する。項目の名前と型が合い、公開 API で作った辞書と内部の並びが一致したときだけ
/// <see cref="IsSupported"/> が true になる。それ以外は呼び出し側が通常の追加処理を使う。
/// </remarks>
internal static class IntDictionaryBuilder
{
    /// <summary>これより少ない件数では、内部配列を取り出す手間が得を上回る。</summary>
    internal const int MinimumCount = 16;

    private const int PairBytes = sizeof(ulong);

    /// <summary>内部配列へ直接書けるか。false なら <see cref="TryFill"/> を呼ばないこと。</summary>
    internal static readonly bool IsSupported;

    private static readonly Func<Dictionary<int, int>, (int[] Buckets, Array Entries)>? s_getArrays;
    private static readonly Action<Dictionary<int, int>, int>? s_commitCount;

    // Dictionary<int, int>.Entry と同じ並び。Next は同じバケットの次の番号(0 始まり)で、終端は -1。
    private struct Entry
    {
        public uint HashCode;
        public int Next;
        public int Key;
        public int Value;
    }

    static IntDictionaryBuilder()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled || !BitConverter.IsLittleEndian)
            return;
        if (!TryCreateAccessors(out var getArrays, out var commitCount) || !MatchesPublicApi(getArrays, commitCount))
            return;
        s_getArrays = getArrays;
        s_commitCount = commitCount;
        IsSupported = true;
    }

    /// <summary>
    /// <paramref name="count"/> 件を <paramref name="dictionary"/> へ入れる。辞書は容量 <paramref name="count"/> で作った直後の空であること。
    /// 重複キーがあれば false を返す。そのとき内部配列は途中まで書かれているので、辞書を捨てること。
    /// </summary>
    internal static bool TryFill(Dictionary<int, int> dictionary, ref readonly byte pairs, int count)
        => Fill(dictionary, in pairs, count, s_getArrays!, s_commitCount!);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Fill(
        Dictionary<int, int> dictionary,
        ref readonly byte pairs,
        int count,
        Func<Dictionary<int, int>, (int[] Buckets, Array Entries)> getArrays,
        Action<Dictionary<int, int>, int> commitCount)
    {
        var (buckets, entryArray) = getArrays(dictionary);
        if (count > entryArray.Length || entryArray.Length != buckets.Length) return false;

        ref int firstBucket = ref MemoryMarshal.GetArrayDataReference(buckets);
        ref Entry entries = ref Unsafe.As<byte, Entry>(ref MemoryMarshal.GetArrayDataReference(entryArray));
        ref byte source = ref Unsafe.AsRef(in pairs);
        uint size = (uint)buckets.Length;
        // HashHelpers.FastMod と同じ式。key % size と常に等しい。
        ulong multiplier = ulong.MaxValue / size + 1;
        for (int i = 0; i < count; i++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, (nint)(uint)i * PairBytes));
            uint key = (uint)pair;
            ref int bucket = ref Unsafe.Add(ref firstBucket, (uint)(((((multiplier * key) >> 32) + 1) * size) >> 32));
            int head = bucket - 1;
            for (int j = head; j >= 0; j = Unsafe.Add(ref entries, j).Next)
            {
                if (Unsafe.Add(ref entries, j).HashCode == key) return false;
            }
            ref Entry entry = ref Unsafe.Add(ref entries, i);
            // int のハッシュ値はキーそのもの。前半は (ハッシュ値, 次の番号)、後半は (キー, 値)。
            Unsafe.WriteUnaligned(ref Unsafe.As<Entry, byte>(ref entry), key | ((ulong)(uint)head << 32));
            Unsafe.WriteUnaligned(ref Unsafe.As<int, byte>(ref entry.Key), pair);
            bucket = i + 1;
        }
        commitCount(dictionary, count);
        return true;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "呼び出し元が RuntimeFeature.IsDynamicCodeCompiled を確かめてから使う。")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "必要な項目がなければ、この高速経路を使わない。")]
    private static bool TryCreateAccessors(
        [NotNullWhen(true)] out Func<Dictionary<int, int>, (int[] Buckets, Array Entries)>? getArrays,
        [NotNullWhen(true)] out Action<Dictionary<int, int>, int>? commitCount)
    {
        getArrays = null;
        commitCount = null;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = typeof(Dictionary<int, int>);
        var bucketsField = type.GetField("_buckets", instance);
        var entriesField = type.GetField("_entries", instance);
        var countField = type.GetField("_count", instance);
        if (bucketsField?.FieldType != typeof(int[]) || countField?.FieldType != typeof(int)
            || entriesField is null || !entriesField.FieldType.IsSZArray)
            return false;

        // 1 件の大きさが違うと自己試験が範囲外へ書くので、先に項目を照合する。
        Type entryType = entriesField.FieldType.GetElementType()!;
        if (!entryType.IsValueType || entryType.GetFields(instance).Length != 4
            || entryType.GetField("hashCode", instance)?.FieldType != typeof(uint)
            || entryType.GetField("next", instance)?.FieldType != typeof(int)
            || entryType.GetField("key", instance)?.FieldType != typeof(int)
            || entryType.GetField("value", instance)?.FieldType != typeof(int))
            return false;

        Type arraysType = typeof((int[], Array));
        var get = new DynamicMethod("ApexGetDictionaryArrays", arraysType, [type], type.Module, true);
        var il = get.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, bucketsField);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, entriesField);
        il.Emit(OpCodes.Newobj, arraysType.GetConstructor([typeof(int[]), typeof(Array)])!);
        il.Emit(OpCodes.Ret);

        var commit = new DynamicMethod("ApexCommitDictionaryCount", typeof(void), [type, typeof(int)], type.Module, true);
        il = commit.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, countField);
        il.Emit(OpCodes.Ret);

        getArrays = get.CreateDelegate<Func<Dictionary<int, int>, (int[] Buckets, Array Entries)>>();
        commitCount = commit.CreateDelegate<Action<Dictionary<int, int>, int>>();
        return true;
    }

    // 公開 API で作った辞書と、内部配列の中身が 1 バイトも違わないことを確かめる。衝突するキーも含める。
    private static bool MatchesPublicApi(
        Func<Dictionary<int, int>, (int[] Buckets, Array Entries)> getArrays,
        Action<Dictionary<int, int>, int> commitCount)
    {
        ReadOnlySpan<int> pairs = [5, 50, -1, 1, int.MinValue, 2, 0, 3, 11, 4, 22, 5, 1_000_003, 6, int.MaxValue, 7];
        int count = pairs.Length / 2;
        var expected = new Dictionary<int, int>(count);
        for (int i = 0; i < pairs.Length; i += 2) expected.Add(pairs[i], pairs[i + 1]);

        var actual = new Dictionary<int, int>(count);
        if (!Fill(actual, in MemoryMarshal.GetReference(MemoryMarshal.AsBytes(pairs)), count, getArrays, commitCount)) return false;

        var (expectedBuckets, expectedEntries) = getArrays(expected);
        var (actualBuckets, actualEntries) = getArrays(actual);
        return actual.Count == count && expectedEntries.Length == actualEntries.Length
            && expectedBuckets.AsSpan().SequenceEqual(actualBuckets)
            && EntryBytes(expectedEntries).SequenceEqual(EntryBytes(actualEntries));
    }

    private static ReadOnlySpan<byte> EntryBytes(Array entries)
        => MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(entries), entries.Length * Unsafe.SizeOf<Entry>());
}
