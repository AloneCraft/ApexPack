#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// 自分で作った型を保存し、元に戻す。
using ApexPack;

var order = new Order
{
    Number = 1001,
    Status = OrderStatus.Paid,
    Customer = new Customer { Name = "佐藤", Birthday = new DateOnly(1990, 4, 1) },
    Items = [new Item { Name = "りんご", Count = 3 }, new Item { Name = "みかん", Count = 5 }],
    Points = new() { ["今回"] = 8, ["合計"] = 120 },
    ScreenColor = "青"
};

byte[] bytes = Serializer.Serialize(order);
Order restored = Serializer.Deserialize<Order>(bytes);

Console.WriteLine($"注文 {restored.Number}: {restored.Customer.Name} さん、{restored.Status}");
foreach (var item in restored.Items)
    Console.WriteLine($"  {item.Name} × {item.Count}");
Console.WriteLine($"ポイント合計: {restored.Points["合計"]}");
Console.WriteLine($"メモ: {restored.Memo ?? "なし"}");
Console.WriteLine($"画面の色: {restored.ScreenColor ?? "保存していない"}");

// 保存する型には [Packable] と partial を付ける。中で使う型にも付ける。
[Packable]
public partial class Order
{
    public int Number { get; set; }
    public OrderStatus Status { get; set; }
    public Customer Customer { get; set; } = new();
    public List<Item> Items { get; set; } = [];
    public Dictionary<string, int> Points { get; set; } = [];
    public string? Memo { get; set; }          // 「なし」があり得る項目には ? を付ける

    [Ignore]                                   // 保存しない項目
    public string? ScreenColor { get; set; }
}

[Packable]
public partial class Customer
{
    public string Name { get; set; } = "";
    public DateOnly Birthday { get; set; }
}

[Packable]
public partial class Item
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public enum OrderStatus { New, Paid, Shipped }

/* 出力
注文 1001: 佐藤 さん、Paid
  りんご × 3
  みかん × 5
ポイント合計: 120
メモ: なし
画面の色: 保存していない
*/
