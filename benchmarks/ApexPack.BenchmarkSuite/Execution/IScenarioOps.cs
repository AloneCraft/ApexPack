using System.Collections.Generic;
using System.Numerics;
using ApexPack.BenchmarkSuite.Models;
using MemoryPack;

namespace ApexPack.BenchmarkSuite.Execution;

/// <summary>
/// Zero-overhead scenario operation contract.
/// Implemented as readonly structs with static abstract methods so the JIT specializes and inlines
/// every serializer/deserializer call inside tight timing loops without delegate or virtual dispatch.
/// </summary>
public interface IScenarioOps<T>
{
    static abstract byte[] ApexSerialize(T value);
    static abstract T ApexDeserialize(byte[] bytes);
    static abstract byte[] MpSerialize(T value);
    static abstract T MpDeserialize(byte[] bytes);
}

public readonly struct StandardOps<T> : IScenarioOps<T> where T : ISerializePackable<T>
{
    public static byte[] ApexSerialize(T value) => ApexPackSerializer.Serialize(value);
    public static T ApexDeserialize(byte[] bytes) => ApexPackSerializer.Deserialize<T>(bytes);
    public static byte[] MpSerialize(T value) => MemoryPackSerializer.Serialize(value);
    public static T MpDeserialize(byte[] bytes) => MemoryPackSerializer.Deserialize<T>(bytes)!;
}

public readonly struct Vector3ArrayOps : IScenarioOps<BenchmarkVector3[]>
{
    public static byte[] ApexSerialize(BenchmarkVector3[] value) => ApexPackSerializer.SerializeUnmanagedArray(value);
    public static BenchmarkVector3[] ApexDeserialize(byte[] bytes) => ApexPackSerializer.DeserializeUnmanagedArray<BenchmarkVector3>(bytes)!;
    public static byte[] MpSerialize(BenchmarkVector3[] value) => MemoryPackSerializer.Serialize(value);
    public static BenchmarkVector3[] MpDeserialize(byte[] bytes) => MemoryPackSerializer.Deserialize<BenchmarkVector3[]>(bytes)!;
}

internal readonly struct PublicOps<T> : IScenarioOps<T>
{
    public static byte[] ApexSerialize(T value) => ApexPackSerializer.Serialize(value);
    public static T ApexDeserialize(byte[] bytes) => ApexPackSerializer.Deserialize<T>(bytes);
    public static byte[] MpSerialize(T value) => MemoryPackSerializer.Serialize(value);
    public static T MpDeserialize(byte[] bytes) => MemoryPackSerializer.Deserialize<T>(bytes)!;
}

public readonly struct GraphOps : IScenarioOps<BenchGraphNode>
{
    public static byte[] ApexSerialize(BenchGraphNode value) => ApexPackSerializer.SerializeWithReferences(value);
    public static BenchGraphNode ApexDeserialize(byte[] bytes) => ApexPackSerializer.DeserializeWithReferences<BenchGraphNode>(bytes);
    public static byte[] MpSerialize(BenchGraphNode value) => MemoryPackSerializer.Serialize(value);
    public static BenchGraphNode MpDeserialize(byte[] bytes) => MemoryPackSerializer.Deserialize<BenchGraphNode>(bytes)!;
}

#if NET11_0_OR_GREATER
internal readonly struct NumericsArrayOps<T> : IScenarioOps<T[]> where T : unmanaged
{
    public static byte[] ApexSerialize(T[] value) => ApexPackSerializer.Serialize(value);
    public static T[] ApexDeserialize(byte[] bytes) => ApexPackSerializer.Deserialize<T[]>(bytes);
    public static byte[] MpSerialize(T[] value) => MemoryPackSerializer.Serialize(value);
    public static T[] MpDeserialize(byte[] bytes) => MemoryPackSerializer.Deserialize<T[]>(bytes)!;
}

internal readonly struct FullJoinOps : IScenarioOps<IEnumerable<(string? Outer, string? Inner)>>
{
    public static byte[] ApexSerialize(IEnumerable<(string? Outer, string? Inner)> value) => ApexPackSerializer.Serialize(value);
    public static IEnumerable<(string? Outer, string? Inner)> ApexDeserialize(byte[] bytes)
        => ApexPackSerializer.Deserialize<IEnumerable<(string? Outer, string? Inner)>>(bytes);
    public static byte[] MpSerialize(IEnumerable<(string? Outer, string? Inner)> value) => MemoryPackSerializer.Serialize(value);
    public static IEnumerable<(string? Outer, string? Inner)> MpDeserialize(byte[] bytes)
        => MemoryPackSerializer.Deserialize<IEnumerable<(string? Outer, string? Inner)>>(bytes)!;
}
#endif
