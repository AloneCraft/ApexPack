#if NET9_0_OR_GREATER
using System;
using System.Collections.Generic;
using IntDictionaryFormatter = ApexPack.SortedDictionaryFormatter<int, int, ApexPack.ScalarFormatter<int>, ApexPack.ScalarFormatter<int>>;

namespace ApexPack;

internal sealed class SortedIntDictionaryRootFormatter : Formatter<SortedDictionary<int, int>?>
{
    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in SortedDictionary<int, int>? value, ref TTracker tracker)
        => IntDictionaryFormatter.Write(ref writer, in value, ref tracker);

    public override SortedDictionary<int, int>? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        => IntDictionaryFormatter.Read(ref reader, ref tracker, ref guard);

    public override bool ReadsOver => true;

    public override SortedDictionary<int, int>? ReadOver<TReader, TTracker, TGuard>(ref TReader reader, SortedDictionary<int, int>? existing, ref TTracker tracker, ref TGuard guard)
        => Overwrite.Read<TReader, TTracker, TGuard, SortedDictionary<int, int>?, IntDictionaryFormatter>(ref reader, existing, ref tracker, ref guard);

    public override byte[] SerializeToArray(scoped in SortedDictionary<int, int>? value)
        => SortedIntDictionaryWire.Write(value);

    public override SortedDictionary<int, int>? Deserialize(ReadOnlySpan<byte> source, out int consumed)
        => SortedIntDictionaryWire.Read(source, out consumed);
}
#endif
