#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// ファイルに保存し、あとで読み込む。
using ApexPack;

string path = Path.Combine(Path.GetTempPath(), "apexpack-sample.bin");

List<Score> scores =
[
    new() { Player = "あおい", Points = 1200 },
    new() { Player = "はると", Points = 950 }
];

// 保存する
await using (var file = File.Create(path))
    await Serializer.SerializeAsync(file, scores);

// 読み込む。ファイルの終わりまでを 1 つの値として読む。
List<Score> loaded;
await using (var file = File.OpenRead(path))
    loaded = await Serializer.DeserializeAsync<List<Score>>(file);

foreach (var score in loaded)
    Console.WriteLine($"{score.Player}: {score.Points} 点");
Console.WriteLine($"ファイルの大きさ: {new FileInfo(path).Length} バイト");

File.Delete(path);

[Packable]
public partial class Score
{
    public string Player { get; set; } = "";
    public int Points { get; set; }
}

/* 出力
あおい: 1200 点
はると: 950 点
ファイルの大きさ: 25 バイト
*/
