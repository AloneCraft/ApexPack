using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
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
        int i = 0;
        if (Sse2.IsSupported)
        {
            ref int pairs = ref Unsafe.As<byte, int>(ref Unsafe.AsRef(in body));
            ref int keyDestination = ref MemoryMarshal.GetArrayDataReference(keys);
            ref int valueDestination = ref MemoryMarshal.GetArrayDataReference(values);
            for (; i < Count; i += 4)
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
                    return null;
                keyBlock.StoreUnsafe(ref keyDestination, (nuint)i);
                valueBlock.StoreUnsafe(ref valueDestination, (nuint)i);
                previous = keyBlock.GetElement(3);
            }
        }
        for (; i < Count; i++)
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryWrite(SortedList<int, int> list, ref byte body)
    {
        if (!Sse2.IsSupported || Keys?.FieldType != typeof(int[]) || Values?.FieldType != typeof(int[])
            || Keys.GetValue(list) is not int[] { Length: >= Count } keys
            || Values.GetValue(list) is not int[] { Length: >= Count } values)
            return false;

        // The backing arrays already follow the list's comparer order.
        ref int keySource = ref MemoryMarshal.GetArrayDataReference(keys);
        ref int valueSource = ref MemoryMarshal.GetArrayDataReference(values);
        ref int output = ref Unsafe.As<byte, int>(ref body);
        for (int i = 0; i < Count; i += 4)
        {
            var keyBlock = Vector128.LoadUnsafe(ref keySource, (nuint)i);
            var valueBlock = Vector128.LoadUnsafe(ref valueSource, (nuint)i);
            Sse2.UnpackLow(keyBlock, valueBlock).StoreUnsafe(ref output, (nuint)(i * 2));
            Sse2.UnpackHigh(keyBlock, valueBlock).StoreUnsafe(ref output, (nuint)(i * 2 + 4));
        }
        if (list.Count != Count) throw new InvalidOperationException("The dictionary changed while it was being serialized.");
        return true;
    }
}
