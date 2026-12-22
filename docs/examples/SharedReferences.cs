#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// 親と子が互いを指すデータを、つながりごと保存する。
using ApexPack;

var parent = new Folder { Name = "写真" };
parent.Children.Add(new Folder { Name = "2026年", Parent = parent });

byte[] bytes = Serializer.Serialize(parent);
Folder restored = Serializer.Deserialize<Folder>(bytes);
Folder child = restored.Children[0];

Console.WriteLine($"{child.Parent?.Name} の中に {child.Name}");
Console.WriteLine($"子の親は、元に戻した親と同じ物: {ReferenceEquals(child.Parent, restored)}");

// PreserveReferences を付けると、同じ物を指していることも保存する。
// 印の分だけ手間が増えるので、つながりが必要な型にだけ付ける。
[Packable(PreserveReferences = true)]
public partial class Folder
{
    public string Name { get; set; } = "";
    public Folder? Parent { get; set; }
    public List<Folder> Children { get; set; } = [];
}

/* 出力
写真 の中に 2026年
子の親は、元に戻した親と同じ物: True
*/
