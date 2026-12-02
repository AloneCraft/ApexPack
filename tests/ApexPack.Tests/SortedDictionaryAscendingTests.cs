using System.Reflection;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class SortedDictionaryAscendingTests
{
    [Fact]
    public void PublicSignedByteDictionaryRoundTripsEntireKeyRange()
    {
        var input = new SortedDictionary<sbyte, int>();
        for (int i = sbyte.MinValue; i <= sbyte.MaxValue; i++)
            input.Add((sbyte)i, i * 100003);

        byte[] wire = ApexPackSerializer.Serialize(input);
        Assert.Equal(3 + 256 * 5, wire.Length);
        Assert.Equal(ApexPackSerializer.Serialize(new Dictionary<sbyte, int>(input)), wire);

        var actual = ApexPackSerializer.Deserialize<SortedDictionary<sbyte, int>>([..wire, 0x42], out int consumed);
        Assert.Equal(wire.Length, consumed);
        Assert.Equal(input.ToArray(), actual.ToArray());
    }

    private const int Count = 1024;
    private const int Header = 3;

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void PublicIntDictionaryRoundTripsAndConsumesOnePayload(int count)
    {
        var input = new SortedDictionary<int, int>();
        for (int i = 0; i < count; i++) input.Add(i - 500, -i);
        byte[] wire = ApexPackSerializer.Serialize(input);
        byte[] expected = ApexPackSerializer.Serialize(new Dictionary<int, int>(input));
        Assert.Equal(expected, wire);
        var output = ApexPackSerializer.Deserialize<SortedDictionary<int, int>>([..wire, 0x42], out int consumed);
        Assert.Equal(wire.Length, consumed);
        Assert.Equal(input.ToArray(), output.ToArray());
        if (count == Count) Assert.InRange(Height(output), 10, 11);
        else Assert.True(Height(output) > 11);
        output.Remove(0);
        output.Add(0, input[0]);
        Assert.Equal(wire, ApexPackSerializer.Serialize(output));
    }

    [Fact]
    public void PublicReferenceDictionaryUsesBulkAndPreservesNullAndWire()
    {
        var input = new SortedDictionary<int, AscendingValue?>();
        for (int i = 0; i < Count; i++)
            input.Add(i - 500, i % 8 == 0 ? null : new AscendingValue { A = i, B = -i });
        byte[] wire = ApexPackSerializer.Serialize(input);
        var output = ApexPackSerializer.Deserialize<SortedDictionary<int, AscendingValue?>>([..wire, 0x42], out int consumed);
        Assert.Equal(wire.Length, consumed);
        Assert.InRange(Height(output), 10, 11);
        Assert.Null(output[-500]);
        Assert.Equal(-1, output[-499]!.B);
        Assert.Equal(wire, ApexPackSerializer.Serialize(output));
    }

    [Fact]
    public void UnsortedPairsUseTheDefaultComparerAndProduceTheSameOutput()
    {
        var source = new Dictionary<int, int>();
        for (int i = Count - 1; i >= 0; i--) source.Add(i, -i);
        byte[] wire = ApexPackSerializer.Serialize(source);
        var output = ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(wire, out int consumed);
        Assert.Equal(wire.Length, consumed);
        Assert.Equal(source.OrderBy(pair => pair.Key).ToArray(), output.ToArray());
        Assert.Same(Comparer<int>.Default, output.Comparer);
    }

    [Fact]
    public void ReferenceDictionaryWithOutOfOrderSuffixSurvivesAnotherRead()
    {
        const int split = Count / 2;
        var source = new Dictionary<int, AscendingValue?>();
        for (int i = 0; i < Count; i++)
        {
            int key = i == split ? i + 1 : i == split + 1 ? i - 1 : i;
            source.Add(key, key % 4 == 0 ? null : new AscendingValue { A = key });
        }
        byte[] unsorted = ApexPackSerializer.Serialize(source);
        var first = ApexPackSerializer.Deserialize<SortedDictionary<int, AscendingValue?>>(unsorted, out int consumed);
        Assert.Equal(unsorted.Length, consumed);

        var second = ApexPackSerializer.Deserialize<SortedDictionary<int, AscendingValue?>>(unsorted);
        second[split + 1]!.A = -1;
        Assert.Equal(split + 1, first[split + 1]!.A);
        Assert.Equal(ApexPackSerializer.Serialize(new SortedDictionary<int, AscendingValue?>(source)),
            ApexPackSerializer.Serialize(first));
    }

    [Fact]
    public void DuplicateIntPairAndTruncatedBodyKeepReaderPosition()
    {
        var source = new Dictionary<int, int>();
        for (int i = 0; i < Count; i++) source.Add(i, i);
        byte[] bytes = ApexPackSerializer.Serialize(source);
        bytes.AsSpan(Header, 4).CopyTo(bytes.AsSpan(Header + 16, 4));
        var reader = new ApexSpanReader(bytes);
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        Assert.IsType<ArgumentException>(ReadFailure<int, ScalarFormatter<int>>(ref reader, ref tracker, ref guard));
        Assert.Equal(Header + 3 * 8, reader.Consumed);

        var truncated = new ApexSpanReader(bytes.AsSpan(0, bytes.Length - 1));
        Assert.IsType<ApexSecurityException>(ReadFailure<int, ScalarFormatter<int>>(ref truncated, ref tracker, ref guard));
        Assert.Equal(Header, truncated.Consumed);

        int publicConsumed = -42;
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(bytes, out publicConsumed));
        Assert.Equal(-42, publicConsumed);
        var limits = new ApexSecurityOptions { MaxCollectionLength = Count - 1 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<SortedDictionary<int, int>>(bytes, in limits));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReferenceFailureKeepsLegacyReaderPosition(bool truncated)
    {
        var values = new SortedDictionary<int, AscendingValue>();
        for (int i = 0; i < Count; i++) values.Add(i, new AscendingValue { A = i, B = -i });
        byte[] bytes = ApexPackSerializer.Serialize(values);
        if (truncated) bytes = bytes[..^1];
        else
        {
            var inspect = new ApexSpanReader(bytes);
            var inspectTracker = new NullReferenceTracker();
            var inspectGuard = new TrustedSecurityGuard();
            inspect.ReadCompactUInt();
            for (int i = 0; i < 17; i++)
            {
                ScalarFormatter<int>.Read(ref inspect, ref inspectTracker, ref inspectGuard);
                PackableFormatter<AscendingValue>.Read(ref inspect, ref inspectTracker, ref inspectGuard);
            }
            bytes.AsSpan(Header, 4).CopyTo(bytes.AsSpan(inspect.Consumed, 4));
        }
        var reader = new ApexSpanReader(bytes);
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        Exception legacyFailure = LegacyFailure(bytes, out int consumed);
        Exception? error = ReadFailure<AscendingValue, PackableFormatter<AscendingValue>>(ref reader, ref tracker, ref guard);
        Assert.Equal(legacyFailure.GetType(), error?.GetType());
        Assert.Equal(consumed, reader.Consumed);
        Assert.Equal(bytes.Length - consumed, reader.Remaining);
    }

    private static Exception? ReadFailure<T, F>(ref ApexSpanReader reader, ref NullReferenceTracker tracker, ref TrustedSecurityGuard guard)
        where F : IApexFormatter<T>
    {
        try { SortedDictionaryFormatter<int, T, ScalarFormatter<int>, F>.Read(ref reader, ref tracker, ref guard); }
        catch (Exception ex) { return ex; }
        return null;
    }

    private static Exception LegacyFailure(byte[] bytes, out int consumed)
    {
        var reader = new ApexSpanReader(bytes);
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        var result = new SortedDictionary<int, AscendingValue>();
        try
        {
            uint count = reader.ReadCompactUInt() - 1;
            for (int i = 0; i < count; i++)
            {
                int key = ScalarFormatter<int>.Read(ref reader, ref tracker, ref guard);
                var value = PackableFormatter<AscendingValue>.Read(ref reader, ref tracker, ref guard);
                result.Add(key, value);
            }
        }
        catch (Exception ex)
        {
            consumed = reader.Consumed;
            return ex;
        }
        throw new InvalidOperationException("The legacy loop should reject this payload.");
    }

    private static int Height<T>(SortedDictionary<int, T> dictionary)
    {
        const BindingFlags access = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object tree = dictionary.GetType().GetField("_set", access)!.GetValue(dictionary)!;
        object? root = tree.GetType().BaseType!.GetField("root", access)!.GetValue(tree);
        return NodeHeight(root);

        static int NodeHeight(object? node)
        {
            if (node is null) return 0;
            Type type = node.GetType();
            return 1 + Math.Max(NodeHeight(type.GetProperty("Left", access)!.GetValue(node)),
                NodeHeight(type.GetProperty("Right", access)!.GetValue(node)));
        }
    }
}

[ApexPackable]
internal partial class AscendingValue
{
    public int A;
    public int B;
}
