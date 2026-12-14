using System;
using System.Collections.Generic;
using ApexPack.BenchmarkSuite.Models;
using ApexPack.Buffers;

namespace ApexPack.BenchmarkSuite.Security;

public sealed record SecurityProbeVectorResult(string Name, bool Blocked, string Detail);

public sealed record SecurityProbeReport(
    int BlockedCount,
    int TotalCount,
    IReadOnlyList<SecurityProbeVectorResult> Vectors)
{
    public bool AllBlocked => BlockedCount == TotalCount;
}

/// <summary>
/// Pure domain runner verifying zero-cost boundary guards against malformed CompactUInt attack payloads.
/// </summary>
public static class SecurityProbeRunner
{
    public static SecurityProbeReport Run()
    {
        var vectors = new SecurityProbeVectorResult[3];
        int blockedCount = 0;

        vectors[0] = Probe(
            "20 億件の配列偽装 (本体 3B)",
            static () => ApexPackSerializer.DeserializeArray<BenchmarkPerson>(CreateCompactUIntBomb(2_000_000_001u, 3)),
            ref blockedCount);

        vectors[1] = Probe(
            "Int32 上限超過の件数偽装 (0xFFFF_FFFE)",
            static () => ApexPackSerializer.DeserializeArray<BenchmarkPerson>(CreateCompactUIntBomb(0xFFFF_FFFEu, 3)),
            ref blockedCount);

        vectors[2] = Probe(
            "10 億文字の文字列長偽装",
            static () =>
            {
                var reader = new ApexSpanReader(CreateCompactUIntBomb((1_000_000_000u << 1) + 1u, 4));
                reader.ReadString();
            },
            ref blockedCount);

        return new SecurityProbeReport(blockedCount, vectors.Length, vectors);
    }

    private static SecurityProbeVectorResult Probe(string name, Action attack, ref int blockedCount)
    {
        try
        {
            attack();
            return new SecurityProbeVectorResult(name, Blocked: false, Detail: "例外が送出されませんでした");
        }
        catch (ApexSecurityException ex)
        {
            blockedCount++;
            return new SecurityProbeVectorResult(name, Blocked: true, Detail: ex.Message);
        }
    }

    // 攻撃データは CompactUInt の 4 バイト形式(0xFE + u32 LE)で件数・長さを偽装する
    private static byte[] CreateCompactUIntBomb(uint header, int padding)
    {
        var bytes = new byte[5 + padding];
        bytes[0] = 0xFE;
        BitConverter.TryWriteBytes(bytes.AsSpan(1), header);
        return bytes;
    }
}
