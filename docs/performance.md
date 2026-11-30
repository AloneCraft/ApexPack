# 性能とデータサイズ

ApexPack と MemoryPack の実測値を、.NET 9、10、11 の最大87シナリオで比較します。グラフの各行が1つのシナリオです。ランタイムごとに、書き込み時間（シリアライズ）、読み込み時間（デシリアライズ）、出力サイズの順に並びます。

- **正の値**は ApexPack の処理時間が短い、または出力が小さいことを示します。書き込み時間の +25% は、同じ入力を25%短い時間で保存できたことを表します。
- **負の値**は ApexPack の処理時間が長い、または出力が大きいことを示します。
- **0%** は表示精度で差がないことを示します。棒の長さは100%で止まり、数値ラベルには実際の比率が表示されます。

[シナリオ別の数値表](benchmark-results.md) · [実測値とメモリ割り当て（CSV）](data/runtime-benchmarks.csv)

## 基本型と文字列

[![Changes in write time, read time, and output size for basic types and strings](images/runtime-benchmarks-basics.png)](images/runtime-benchmarks-basics.png)

## 継承と入れ子のオブジェクト

[![Changes for inheritance and nested objects](images/runtime-benchmarks-models.png)](images/runtime-benchmarks-models.png)

## 大きな入力と .NET 11 の機能

[![Changes for large payloads and .NET 11 features](images/runtime-benchmarks-large.png)](images/runtime-benchmarks-large.png)

## 値型と参照型

[![Changes for single values and arrays of value types and reference types](images/runtime-benchmarks-shapes.png)](images/runtime-benchmarks-shapes.png)

## 配列・リスト・辞書

[![Changes for arrays, lists, and dictionaries](images/runtime-benchmarks-collections.png)](images/runtime-benchmarks-collections.png)

## 木構造・共有参照・循環参照

[![Changes for trees, shared references, and cycles](images/runtime-benchmarks-graphs.png)](images/runtime-benchmarks-graphs.png)

## null を許容する参照

[![Changes for required and nullable references](images/runtime-benchmarks-nullability.png)](images/runtime-benchmarks-nullability.png)

<a id="how-the-benchmarks-were-run"></a>

## 測定条件と再計測

2026年11月25日に、同じ Windows x64 マシンと Release ビルドを使い、MemoryPack 1.21.4 と比較しました。.NET 9.0.23 と 10.0.15 はそれぞれ84件、.NET 11.0.0 は87件です。処理時間は11ラウンドの中央値です。測定順は両ライブラリを交互に先にしました。

通常は1プロセスあたり最大8件を測定し、GC ヒープ上限を384 MiBに設定しました。1,000ノードのオブジェクトグラフは個別のプロセスで、ヒープ上限を1 GiB、`DOTNET_GCConserveMemory=9` として測定しました。各ランタイムとシナリオで両ライブラリの条件をそろえています。割り当て量は、ウォームアップ後に測定スレッドで実行した64回の平均です。

再計測では、リポジトリのルートで `net9.0`、`net10.0`、`net11.0` のいずれかを指定します。

```sh
dotnet run --project benchmarks/ApexPack.Benchmarks -c Release -f net11.0 -- --json benchmark-net11.json
```

`--verify benchmark-payload-net11.json` を指定すると、復元結果を検証し、処理時間の計測を省いて出力サイズと割り当て量を保存します。

README の表と実測値を更新するには、新しい比較 CSV を `tools/UpdateBenchmarkReadme.ps1` に渡します。Pillow を入れた Windows で `python tools/generate_benchmark_infographics.py` を実行すると、7枚のグラフと数値表を更新できます。

## null を含む配列の追加測定

固定長の nullable 値の配列では、ApexPack はビットマップと存在する値だけを保存します。MemoryPack は null を含む全要素のメモリレイアウトをコピーします。要素のサイズと null の割合を変え、時間と出力サイズへの影響を測定しました。[ApexPack の保存形式](WireFormat.md)

[![Output size savings and speed ratios for nullable arrays with different element sizes and shares of null values](images/nullable-array-tradeoff.png)](images/nullable-array-tradeoff.png)

速度比は **MemoryPack の時間 ÷ ApexPack の時間**です。1.00を超えると ApexPack、1.00を下回ると MemoryPack のほうが短時間です。点は、2回の実行で速いライブラリが入れ替わった条件を示します。

| 要素数 | 要素サイズ | null の割合 | 出力サイズの削減率 | 書き込み速度比 | 読み込み速度比 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 1 B | 33% | 60% | 0.11 | 0.19 |
| 10,000 | 16 B | 67% | 77% | 2.51 | 0.78 |
| 1,000 | 128 B | 90% | 90% | 6.56 | 0.90 |

[![Output size and time per array at a 33% null rate](images/nullable-array-absolute.png)](images/nullable-array-absolute.png)

横軸は1要素あたりのバイト数で、目盛りごとに2倍になります。縦軸は対数目盛りで、出力サイズ（KiB）または配列1個あたりの処理時間（µs）を示します。時間には、API が返す配列の割り当ても含まれます。

追加測定は2026年11月16日に、Windows x64、Intel Core i7-14700F、.NET 11.0.0、MemoryPack 1.21.4 で実施しました。要素数は1,000と10,000、要素サイズは1〜128バイトの8段階、null の割合は0〜90%の5段階です。全80条件を2プロセスで各5ラウンド実行し、各条件で出力サイズと復元値を検証しました。[全80条件の実測値（CSV）](data/nullable-array-benchmarks.csv)
