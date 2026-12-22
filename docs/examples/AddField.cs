#:property TargetFramework=net10.0
#:project ../../src/ApexPack.Core/ApexPack.Core.csproj
#:project ../../src/ApexPack.Generator/ApexPack.Generator.csproj

// 項目を後から増やしても、古いデータを読めるようにする。
//
// ApexPack は項目の名前を保存しない。型の項目を増やすと、前に保存したデータを正しく読めなくなる。
// 長く残すデータは、最初から「版の番号」を付けて保存しておく。
using ApexPack;

// 前のプログラムが保存したデータ
byte[] oldBytes = Serializer.Serialize<ISettings>(new SettingsV1 { Volume = 70 });

// 今のプログラムが保存するデータ
byte[] newBytes = Serializer.Serialize<ISettings>(new SettingsV2 { Volume = 40, Language = "en" });

Show("古いデータ", Load(oldBytes));
Show("新しいデータ", Load(newBytes));

// どの版でも、今の型にそろえて返す。
static SettingsV2 Load(byte[] bytes) => Serializer.Deserialize<ISettings>(bytes) switch
{
    SettingsV2 current => current,
    SettingsV1 old => new SettingsV2 { Volume = old.Volume, Language = "ja" },
    _ => throw new InvalidDataException("知らない版です。")
};

static void Show(string title, SettingsV2 settings) =>
    Console.WriteLine($"{title}: 音量 {settings.Volume}、言語 {settings.Language}");

// 項目を増やすときは、新しい型と新しい番号を足す。前の型と番号は変えない。
[Packable]
[Union(1, typeof(SettingsV1))]
[Union(2, typeof(SettingsV2))]
public partial interface ISettings;

[Packable]
public partial class SettingsV1 : ISettings
{
    public int Volume { get; set; }
}

[Packable]
public partial class SettingsV2 : ISettings
{
    public int Volume { get; set; }
    public string Language { get; set; } = "";
}

/* 出力
古いデータ: 音量 70、言語 ja
新しいデータ: 音量 40、言語 en
*/
