using System;
using System.Collections.Generic;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: Type 指定(非ジェネリック)の入口は、同じ型を型引数で指定した入口と同じバイト列を書き、同じ値を返す。
/// </summary>
public class NonGenericApiTests
{
    [Fact]
    public void CollectionMappingsAgreeForGeneratedMembersAndRuntimeTypes()
    {
        var value = new CollectionMappingFixture
        {
            Numbers = [1, 2, 3],
            Scores = new() { ["A"] = 17 },
        };
        var members = Serializer.Serialize(value);
        byte[] numbers = Serializer.Serialize(typeof(List<int>), value.Numbers);
        byte[] scores = Serializer.Serialize(typeof(Dictionary<string, int>), value.Scores);
        Assert.True(members.AsSpan().EndsWith(numbers.Concat(scores).ToArray()));
        var restored = Serializer.Deserialize<CollectionMappingFixture>(members);
        Assert.Equal(value.Numbers, restored.Numbers);
        Assert.Equal(value.Scores, restored.Scores);
        Assert.Equal(value.Scores, (Dictionary<string, int>?)Serializer.Deserialize(typeof(Dictionary<string, int>), scores));
    }

    [Fact]
    public void SameBytesAsGeneric()
    {
        Assert.Equal(Serializer.Serialize(42), Serializer.Serialize(typeof(int), 42));
        Assert.Equal(Serializer.Serialize("abc"), Serializer.Serialize(typeof(string), "abc"));
        var list = new List<int> { 1, 2, 3 };
        Assert.Equal(Serializer.Serialize(list), Serializer.Serialize(typeof(List<int>), list));
        var padded = new TrailingPadded { A = 1, B = 2 };
        Assert.Equal(Serializer.Serialize(padded), Serializer.Serialize(typeof(TrailingPadded), padded));
    }

    [Fact]
    public void NullWritesDefault()
    {
        // 値型の null は既定値、参照型の null は null として書く
        Assert.Equal(Serializer.Serialize(0), Serializer.Serialize(typeof(int), null));
        Assert.Equal(Serializer.Serialize<string?>(null), Serializer.Serialize(typeof(string), null));
        Assert.Equal(Serializer.Serialize<int?>(null), Serializer.Serialize(typeof(int?), null));
    }

    [Fact]
    public void RoundTrip()
    {
        var bytes = Serializer.Serialize(typeof(int[]), new[] { 5, 6 });
        Assert.Equal(new[] { 5, 6 }, (int[]?)Serializer.Deserialize(typeof(int[]), bytes));
        Assert.Equal(7, Serializer.Deserialize(typeof(int), Serializer.Serialize(7)));
        Assert.Null(Serializer.Deserialize(typeof(string), Serializer.Serialize<string?>(null)));

        // 消費したバイト数は型引数つきの入口と同じ(後ろに余分なバイトがあっても読まない)
        var tail = new byte[bytes.Length + 3];
        bytes.CopyTo(tail, 0);
        Serializer.Deserialize<int[]>(tail, out int expected);
        Serializer.Deserialize(typeof(int[]), tail, out int consumed);
        Assert.Equal(expected, consumed);
        Assert.Equal(bytes.Length, consumed);
    }

    [Fact]
    public void Errors()
    {
        Assert.Throws<ArgumentNullException>(() => Serializer.Serialize((Type)null!, 1));
        Assert.Throws<ArgumentNullException>(() => Serializer.Deserialize((Type)null!, new byte[4]));
        Assert.Throws<InvalidCastException>(() => Serializer.Serialize(typeof(int), "not int"));
    }
}

[Packable]
internal partial struct CollectionMappingFixture
{
    public List<int> Numbers;
    public Dictionary<string, int> Scores;
}
