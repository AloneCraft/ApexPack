using System;
using System.Linq;

namespace ApexPack;

/// <summary>
/// 書くと、渡された変数の中身を変え得るものに付ける印。MemoryPack 互換の型(書込のコールバック)には生成コードが付ける。
/// MemoryPack 互換の手書きフォーマッタの橋渡しにも付く。
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public interface IChangesSourceOnWrite;

/// <summary>
/// 要素を写してから書く必要があるか。MemoryPack は多次元配列と SortedList の要素を写してから書くので、
/// コールバックなどが値を変えても元の配列は変わらない。型ごとの static readonly なので、ほかの型では Tier1 の JIT が分岐ごと消す。
/// </summary>
internal static class ChangesSourceOnWrite<T, TFormatter>
    where TFormatter : IFormatter<T>
{
    public static readonly bool Value = Check(typeof(T))
        // 実行時に決まるフォーマッタは、どうせこの後で使うので、ここで決めてよい
        || Check(typeof(TFormatter) == typeof(CachedFormatter<T>) ? FormatterCache<T>.Instance.GetType() : typeof(TFormatter));

    private static bool Check(Type type)
    {
        if (typeof(IChangesSourceOnWrite).IsAssignableFrom(type)) return true;
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        // タプルの要素で実行時に決まるものは、中身を調べずに写す側へ倒す
        return definition == typeof(CachedFormatter<>)
            || (definition == typeof(FormatterAdapter<,>) || definition.Name.StartsWith("ValueTupleFormatter`", StringComparison.Ordinal))
                && type.GetGenericArguments().Any(Check);
    }
}
