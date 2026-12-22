#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// 種類の違う物を、1 つのリストに入れて保存する。
using ApexPack;

List<Shape> shapes =
[
    new Circle { Name = "丸", Radius = 2 },
    new Box { Name = "箱", Width = 3, Height = 4 }
];

byte[] bytes = Serializer.Serialize(shapes);

foreach (Shape shape in Serializer.Deserialize<List<Shape>>(bytes))
{
    string size = shape switch
    {
        Circle circle => $"半径 {circle.Radius}",
        Box box => $"幅 {box.Width}、高さ {box.Height}",
        _ => "知らない形"
    };
    Console.WriteLine($"{shape.Name}: {size}");
}

// 番号は、データの中で種類を見分ける印になる。一度使った番号は変えない。
[Packable]
[Union(0, typeof(Circle))]
[Union(1, typeof(Box))]
public abstract partial class Shape
{
    public string Name { get; set; } = "";
}

[Packable]
public partial class Circle : Shape
{
    public double Radius { get; set; }
}

[Packable]
public partial class Box : Shape
{
    public double Width { get; set; }
    public double Height { get; set; }
}

/* 出力
丸: 半径 2
箱: 幅 3、高さ 4
*/
