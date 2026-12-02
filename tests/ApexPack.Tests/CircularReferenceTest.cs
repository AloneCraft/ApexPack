using System;
using Xunit;
using ApexPack;
using ApexPack.Buffers;

namespace ApexPack.Tests;

public class CircularReferenceTest
{
    [Fact]
    public void StandardDag_WithoutTracking_WorksFast()
    {
        var node1 = new Node { Value = 1 };
        var node2 = new Node { Value = 2 };
        node1.Next = node2;

        byte[] bytes = ApexPackSerializer.Serialize(node1);
        var result = ApexPackSerializer.Deserialize<Node>(bytes);

        Assert.Equal(1, result.Value);
        Assert.NotNull(result.Next);
        Assert.Equal(2, result.Next.Value);
        Assert.Null(result.Next.Next);
    }

    [Fact]
    public void CircularReference_WithOptInTracking_PreservesIdentity()
    {
        var nodeA = new Node { Value = 100 };
        var nodeB = new Node { Value = 200 };
        nodeA.Next = nodeB;
        nodeB.Next = nodeA; // Circular reference: A -> B -> A

        byte[] bytes = ApexPackSerializer.SerializeWithReferences(nodeA);
        var restoredA = ApexPackSerializer.DeserializeWithReferences<Node>(bytes);

        Assert.Equal(100, restoredA.Value);
        Assert.NotNull(restoredA.Next);
        Assert.Equal(200, restoredA.Next.Value);
        Assert.NotNull(restoredA.Next.Next);
        // Identity preserved!
        Assert.Same(restoredA, restoredA.Next.Next);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(40, 35)]
    public void CircularReference_ResolvesBackReferenceAcrossTrackerCapacity(int count, int backReference)
    {
        var nodes = new Node[count];
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = new Node { Value = i };
            if (i > 0) nodes[i - 1].Next = nodes[i];
        }
        nodes[^1].Next = nodes[backReference];

        byte[] bytes = ApexPackSerializer.SerializeWithReferences(nodes[0]);
        Node? current = ApexPackSerializer.DeserializeWithReferences<Node>(bytes);

        Node? expectedReference = null;
        for (int i = 0; i < count; i++)
        {
            Assert.NotNull(current);
            Assert.Equal(i, current.Value);
            if (i == backReference) expectedReference = current;
            current = current.Next;
        }
        Assert.Same(expectedReference, current);
    }

    [Theory]
    [InlineData((byte)2)]
    [InlineData((byte)3)]
    public void CircularReference_RejectsBackReferenceBeforeRegistration(byte header)
    {
        byte[] bytes = [header];
        Assert.Throws<InvalidOperationException>(() => ApexPackSerializer.DeserializeWithReferences<Node>(bytes));
    }

    [Fact]
    public void ReferenceHeaders_DistinguishEqualObjectsAndKeepPublicIds()
    {
        var first = new string('a', 1);
        var second = new string('a', 1);
        var tracker = new ActiveReferenceTracker();
        try
        {
            Assert.False(tracker.TryGetReferenceId(first, out _));
            tracker.Register(first, 42);
            Span<byte> bytes = stackalloc byte[4];
            var writer = new ApexSpanWriter(bytes);
            Assert.False(ApexReferenceHeader.Write(ref writer, first, ref tracker));
            Assert.True(ApexReferenceHeader.Write(ref writer, second, ref tracker));
            Assert.False(ApexReferenceHeader.Write(ref writer, second, ref tracker));
            Assert.False(ApexReferenceHeader.Write(ref writer, null, ref tracker));
            Assert.Equal(new byte[] { 44, 1, 2, 0 }, bytes.ToArray());
        }
        finally
        {
            tracker.Dispose();
        }
    }

    [Fact]
    public void DisposedReadTracker_ClearsOutOfOrderRegistrations()
    {
        var restored = new object();
        var tracker = new ActiveReferenceTracker();
        try
        {
            tracker.Register(restored, 63);
            tracker.Register(new object(), 1);
            Assert.True(tracker.TryGetObject(63, out var last));
            Assert.Same(restored, last);
        }
        finally
        {
            tracker.Dispose();
        }

        var next = new ActiveReferenceTracker();
        try
        {
            next.Register(new object(), 1);
            Assert.False(next.TryGetObject(63, out _));
        }
        finally
        {
            next.Dispose();
        }
    }

    [Fact]
    public void ReferenceHeaders_UseCustomTrackersAssignedId()
    {
        var tracker = new CustomTracker();
        var value = new object();
        Span<byte> bytes = stackalloc byte[3];
        var writer = new ApexSpanWriter(bytes);
        Assert.True(ApexReferenceHeader.Write(ref writer, value, ref tracker));
        Assert.False(ApexReferenceHeader.Write(ref writer, value, ref tracker));
        Assert.False(ApexReferenceHeader.Write(ref writer, null, ref tracker));
        Assert.Equal(new byte[] { 1, 33, 0 }, bytes.ToArray());
        Assert.Equal(2, tracker.Lookups);
        Assert.Equal(1, tracker.Reservations);
    }

    private struct CustomTracker : IReferenceTracker
    {
        public static bool IsTrackingEnabled => true;
        public int Lookups;
        public int Reservations;
        private object? _target;
        private uint _id;

        public uint NextId() => (uint)(30 + ++Reservations);
        public void Register(object obj, uint id) => (_target, _id) = (obj, id);
        public bool TryGetReferenceId(object obj, out uint id)
        {
            Lookups++;
            id = _id;
            return ReferenceEquals(obj, _target);
        }
        public bool TryGetObject(uint id, out object? obj)
        {
            obj = id == _id ? _target : null;
            return obj != null;
        }
    }
}
