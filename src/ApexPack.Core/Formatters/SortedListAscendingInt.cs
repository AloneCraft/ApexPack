using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ApexPack.Buffers;

namespace ApexPack;

internal static class SortedListAscendingInt
{
    internal const int Count = 1024;
    private const int BodyBytes = Count * sizeof(ulong);
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? Keys = typeof(SortedList<int, int>).GetField("keys", Instance);
    private static readonly FieldInfo? Values = typeof(SortedList<int, int>).GetField("values", Instance);
    private static readonly FieldInfo? Size = typeof(SortedList<int, int>).GetField("_size", Instance);
    private static readonly FieldInfo? Version = typeof(SortedList<int, int>).GetField("version", Instance);
    private static readonly object CountBox = Count;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static SortedList<int, int>? TryRead(ref ApexSpanReader reader)
    {
        if (Keys?.FieldType != typeof(int[]) || Values?.FieldType != typeof(int[])
            || Size?.FieldType != typeof(int) || Version?.FieldType != typeof(int))
            return null;

        ref readonly byte body = ref reader.GetSpanReference(BodyBytes);
        var list = new SortedList<int, int>(Count);
        var keys = (int[])Keys.GetValue(list)!;
        var values = (int[])Values.GetValue(list)!;
        int previous = 0;
        for (int i = 0; i < Count; i++)
        {
            ulong pair = Unsafe.ReadUnaligned<ulong>(in Unsafe.Add(ref Unsafe.AsRef(in body), i * sizeof(ulong)));
            int key = unchecked((int)pair);
            if (i > 0 && key <= previous) return null;
            keys[i] = key;
            values[i] = unchecked((int)(pair >> 32));
            previous = key;
        }
        Size.SetValue(list, CountBox);
        Version.SetValue(list, CountBox);
        reader.Advance(BodyBytes);
        return list;
    }
}


