namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>計測項目の組。公開チャートの項目と、null 許容配列の条件表は、別々に集める。</summary>
public enum BenchmarkCatalog
{
    Standard,
    NullableArrays,
}
