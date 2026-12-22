#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// 他人から届いたデータを、上限を決めて読む。
using ApexPack;

// このアプリで受け取ってよい大きさに合わせる。
var limits = new SecurityOptions
{
    MaxCollectionLength = 100,   // 1 つの並びの件数
    MaxTotalElements = 1_000,    // 全部の並びの合計
    MaxDepth = 8                 // 入れ子の深さ
};

byte[] good = Serializer.Serialize(new Message { From = "あおい", Numbers = [1, 2, 3] });
byte[] cut = good[..^1];
byte[] tooMany = Serializer.Serialize(new Message { From = "だれか", Numbers = new int[101] });

Read("正しいデータ", good);
Read("途中で切れたデータ", cut);
Read("件数が多すぎるデータ", tooMany);

void Read(string title, byte[] bytes)
{
    try
    {
        Message message = Serializer.DeserializeSafe<Message>(bytes, in limits);
        // 形が正しくても、値が正しいとは限らない。範囲などは自分で調べる。
        Console.WriteLine($"{title}: 読めた（{message.From}、{message.Numbers.Length} 件）");
    }
    catch (PackSecurityException)
    {
        Console.WriteLine($"{title}: 断った");
    }
}

[Packable]
public partial class Message
{
    public string From { get; set; } = "";
    public int[] Numbers { get; set; } = [];
}

/* 出力
正しいデータ: 読めた（あおい、3 件）
途中で切れたデータ: 断った
件数が多すぎるデータ: 断った
*/
