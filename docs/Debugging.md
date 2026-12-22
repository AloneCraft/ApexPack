# デバッグ起動

Visual Studio と Visual Studio Code の両方で、次の実行対象を選んで F5 で起動できます。構成名は両方の IDE で一致させています。

| 起動メニューの名前 | プロジェクト / スクリプト | ターゲットフレームワーク | 用途 |
| --- | --- | --- | --- |
| `.NET: Refactoring Benchmarks` | `benchmarks/ApexPack.RefactoringBenchmarks` | `net11.0` | Generator とランタイムの最適化前後を測る専用ベンチマーク |
| `.NET: Launch BenchmarkGui (Desktop)` | `benchmarks/ApexPack.BenchmarkGui` | `net11.0-desktop` | Uno Platform (Skia Desktop) 版ベンチマーク・検証 GUI |
| `.NET: Launch BenchmarkGui (Browser)` | `benchmarks/ApexPack.BenchmarkGui` | `net10.0-browserwasm` | Uno Platform (WebAssembly) 版ブラウザー動作確認 GUI（開発サーバー） |
| `.NET: Launch Benchmarks (Console)` | `benchmarks/ApexPack.Benchmarks` | `net11.0` | コンソールベンチマーク / `--verify` / `--cli` / `--json` |
| `.NET: Launch GitHub Pages (Static HTML)` | `tools/Build-GitHubPages.ps1` + `tools/Serve-GitHubPages.ps1` | `net10.0-browserwasm` + DocFX | GitHub Pages 公開用静的 HTML（比較チャート＋WASM 体験版）のローカル起動 |
| `.NET: Sample QuickStart` | `samples/QuickStart` | `net10.0` | サンプル: まず動かす |
| `.NET: Sample OwnType` | `samples/OwnType` | `net10.0` | サンプル: 自分の型を保存する |
| `.NET: Sample SaveToFile` | `samples/SaveToFile` | `net10.0` | サンプル: ファイルに保存する |
| `.NET: Sample MixedTypes` | `samples/MixedTypes` | `net10.0` | サンプル: 種類の違う物をまとめる |
| `.NET: Sample AddField` | `samples/AddField` | `net10.0` | サンプル: 項目を後から増やす |
| `.NET: Sample SharedReferences` | `samples/SharedReferences` | `net10.0` | サンプル: 互いを指すデータを保存する |
| `.NET: Sample UntrustedData` | `samples/UntrustedData` | `net10.0` | サンプル: 他人のデータを安全に読む |

サンプルのコードは `docs/examples` の `.cs` が正本です。`samples` には、それを読み込んで IDE から動かすためのプロジェクトだけを置きます。設定は `samples/Directory.Build.props` にまとめてあります。サンプルを足すときは、同じ名前の `.cs` とプロジェクトを作り、下の「同時に更新するファイル」も直します。Release でも 1 行ずつ止められるように、サンプルだけ最適化を切っています。

## 必要な SDK・環境

- `.NET 10 SDK` 以上（`ApexPack.BenchmarkGui` の `net10.0-browserwasm` ビルドおよび DocFX メタデータ生成に必要）
- `.NET 11 SDK` 以上（`ApexPack.BenchmarkGui` の `net11.0-desktop` および各ベンチマークの `net11.0` ビルドに必要）
- WebAssembly 実行パック（`Microsoft.NET.Runtime.WebAssembly.Sdk` / `wasm-tools`）
- DocFX CLI（`docfx` 2.81.0 以上、`dotnet tool install -g docfx --version 2.81.0`）
- `ApexPack.BenchmarkGui` は `Uno.Sdk/7.0.22` Single Project 構成のため、Desktop（Skia）と Browser（WebAssembly）を同一プロジェクトから起動できます。
- ブラウザー版（および静的 HTML 版 `/demo/`）はパフォーマンス計測値の比較ではなく動作確認用途です。既定で軽量な `Browser` プロファイルが選ばれ、1 シナリオ完了ごとに結果行と KPI サマリーが順次表示されます。実行速度の比較は [統合トップページ（ベンチマーク比較チャート）](index.html#charts) の Windows 実測データをご参照ください。`MemoryPack テスト比較` タブは、Desktop 版ではテストを別プロセスで、ブラウザー版では画面と同じプロセスで実行します。ブラウザー版はビルド済みのテストを一緒に配るので、「ビルドして実行」はありません。

## Visual Studio

`ApexPack.slnx` を開き、ベンチマークプロジェクトがアンロードされていないことを確認してから、ツールバーの起動メニューで上の名前を選びます。ソリューション エクスプローラーにプロジェクトがアンロード済みと表示されている場合は、起動前に対象プロジェクトを再読み込みします。

Visual Studio 2022 17.11 以降の共有プロファイルはリポジトリ直下の `ApexPack.slnLaunch` にあり、`ApexPack.BenchmarkGui` の Desktop / Browser / GitHub Pages (Static HTML) 切替は `benchmarks/ApexPack.BenchmarkGui/Properties/launchSettings.json` のプロファイル名（`DebugTarget`）で指定しています。

サンプルは、ソリューション エクスプローラーの `samples` で見たいプロジェクトを右クリックし、「スタートアップ プロジェクトに設定」を選んで F5 を押しても動きます。

### 起動プロファイルが表示されない場合

1. `ApexPack.slnx` を開いていることを確認します。`ApexPack.slnLaunch` は開くプロジェクトではなく、ソリューションの横に置く共有設定です。
2. `Enable Multi-Project Launch Profiles` の設定が表示されるバージョンでは有効であることを確認します。
3. ソリューション エクスプローラーで、少なくとも起動するベンチマークプロジェクトを再読み込みします。ノード名に「アンロード済み」と表示されている間は、そのプロジェクトを起動できません。
4. まだ出ない場合は、Visual Studio を再起動してソリューションを開き直し、リポジトリ直下の `ApexPack.slnLaunch` が存在することを確認します。

## Visual Studio Code

リポジトリをワークスペースとして開き、実行とデバッグの構成メニューから同じ名前を選び、起動します（ベンチマーク計測時はデバッガーを付けない `Ctrl+F5` を推奨）。`.vscode/launch.json` が起動構成、`.vscode/tasks.json` が起動前に行う Release ビルド・静的 HTML ビルドおよびローカルサーバー起動を定義します。

- `.NET: Launch BenchmarkGui (Desktop)`: `net11.0-desktop` を Release ビルドして `coreclr` デバッガーで起動します。
- `.NET: Launch BenchmarkGui (Browser)`: `net10.0-browserwasm` を Release ビルドして `http://localhost:5050` で WebAssembly 開発サーバーを起動し、ブラウザー（Edge）を開きます。
- `.NET: Launch GitHub Pages (Static HTML)`: `tools/Build-GitHubPages.ps1` で DocFX サイトと `net10.0-browserwasm` 静的 HTML を `docs/_site/` へ生成し、`http://localhost:5055/` を開きます。

## CLI からの直接起動

```powershell
# Desktop (Skia)
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net11.0-desktop

# Browser (WebAssembly 開発サーバー)
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net10.0-browserwasm

# GitHub Pages 静的 HTML ビルド＆ローカル配信
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-GitHubPages.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Serve-GitHubPages.ps1 -OpenBrowser
```

## 同時に更新するファイル

プロジェクトの追加・削除・改名、ターゲットフレームワーク、起動名の変更時は、`ApexPack.slnLaunch`、`.vscode/launch.json`、`.vscode/tasks.json`、`AGENTS.md`、`docs/Debugging.md` を同時に更新します。
