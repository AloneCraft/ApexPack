# C# ファイル1本で始める

.NET 10 SDK 以降のファイルベースアプリとして、[QuickStart.cs](examples/QuickStart.cs) を実行できます。`#:project` は同じチェックアウト内の `ApexPack.Core` を参照します。[ソース ZIP](https://github.com/AloneCraft/ApexPack/archive/refs/heads/main.zip) を展開するか、Git で取得します。プロジェクトのルートで、次のコマンドを実行してください。

```sh
dotnet run --file docs/examples/QuickStart.cs
```

[!code-csharp[](examples/QuickStart.cs)]

```text
Payload: 14 bytes
Restored: 10, null, 30, 40
```

[`Serialize`](xref:ApexPack.ApexPackSerializer.Serialize%60%601%28%60%600%29) は配列を `byte[]` に書き出します。[`Deserialize<int?[]>`](xref:ApexPack.ApexPackSerializer.Deserialize%60%601%28System.ReadOnlySpan%7BSystem.Byte%7D%29) には復元したい型を指定します。この例では、整数と null の位置が元の配列と一致することを確認しています。

[Microsoft Learn のファイルベースアプリの解説](https://learn.microsoft.com/ja-jp/dotnet/core/sdk/file-based-apps)


## 独自の型を扱う

利用側の C# プロジェクトで `ApexPack.Core.csproj` を参照し、`ApexPack.Generator.csproj` をソース生成器として参照します。生成器の `ProjectReference` には `OutputItemType="Analyzer"` と `ReferenceOutputAssembly="false"` を指定します。プロジェクトへのパスは利用側の配置に合わせます。

シリアライズする型を `partial` にし、[`ApexPackable`](xref:ApexPack.ApexPackableAttribute) 属性を付けます。

```csharp
using ApexPack;

[ApexPackable]
public partial class Reading
{
    public int? Value { get; set; }
}
```
