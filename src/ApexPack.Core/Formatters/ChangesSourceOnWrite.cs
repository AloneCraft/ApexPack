using System;
using System.Linq;
using System.Runtime.CompilerServices;

namespace ApexPack;

/// <summary>
/// 生成コード用: MemoryPack 互換の型のうち、書込のコールバックが渡された変数の中身を変え得るものに付ける印。
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public interface IChangesSourceOnWrite;

/// <summary>
/// 要素を写してから書く必要がある型か。MemoryPack は多次元配列と SortedList の要素を写してから書くので、
/// コールバックが値を変えても元の配列は変わらない。型ごとの static readonly なので、ほかの型では Tier1 の JIT が分岐ごと消す。
/// </summary>
internal static class ChangesSourceOnWrite<T>
{
    public static readonly bool Value = Check(typeof(T));

    private static bool Check(Type type)
        => typeof(IChangesSourceOnWrite).IsAssignableFrom(type)
           || type.IsValueType && type.IsGenericType && typeof(ITuple).IsAssignableFrom(type) && type.GetGenericArguments().Any(Check);
}
