# ApexPack

C# のデータを小さなバイトの並びに変え、あとで元に戻すライブラリです。.NET 9・10・11 で使えます。

A compact binary serializer for .NET 9, 10 and 11.

## 導入 / Install

`ApexPack.Core` と `ApexPack.Generator` の両方を追加します。

```sh
dotnet add package ApexPack.Core
dotnet add package ApexPack.Generator
```

## 使い方 / Usage

```csharp
using ApexPack;

var source = new Reading { Value = 42 };
byte[] bytes = Serializer.Serialize(source);
var restored = Serializer.Deserialize<Reading>(bytes);

[Packable]
public partial class Reading
{
    public int Value { get; set; }
}
```

- [ドキュメント / Documentation](https://alonecraft.com/ApexPack/)
- [GitHub](https://github.com/AloneCraft/ApexPack)
