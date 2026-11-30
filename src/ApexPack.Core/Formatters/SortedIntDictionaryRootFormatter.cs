#if NET9_0 || NET10_0
using System;
using System.Collections.Generic;
using IntDictionaryFormatter = ApexPack.SortedDictionaryFormatter<int, int, ApexPack.ScalarFormatter<int>, ApexPack.ScalarFormatter<int>>;

namespace ApexPack;

internal sealed class SortedIntDictionaryRootFormatter : ApexFormatter<SortedDictionary<int, int>?>
{
    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in SortedDictionary<int, int>? value, ref TTracker tracker)
        => IntDictionaryFormatter.Write(ref writer, in value, ref tracker);

    public override SortedDictionary<int, int>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => IntDictionaryFormatter.Read(ref reader, ref tracker, ref guard);

    public override byte[] SerializeToArray(scoped in SortedDictionary<int, int>? value)
        => SortedIntDictionaryWire.Write(value);

    public override SortedDictionary<int, int>? Deserialize(ReadOnlySpan<byte> source, out int consumed)
        => SortedIntDictionaryWire.Read(source, out consumed);
}
#endif
