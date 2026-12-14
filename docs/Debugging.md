# デバッグ起動

Visual Studio と Visual Studio Code の両方で、次の実行対象を選んで F5 で起動できます。構成名は両方の IDE で一致させています。

| 起動メニューの名前 | プロジェクト | ターゲットフレームワーク | 用途 |
| --- | --- | --- | --- |
| `.NET: Refactoring Benchmarks` | `benchmarks/ApexPack.RefactoringBenchmarks` | `net9.0` | Generator とランタイムの最適化前後を測る専用ベンチマーク |
| `.NET: Launch BenchmarkGui (Desktop)` | `benchmarks/ApexPack.BenchmarkGui` | `net10.0-desktop` | Uno Platform (Skia Desktop) 版ベンチマーク・検証 GUI |
| `.NET: Launch BenchmarkGui (Browser)` | `benchmarks/ApexPack.BenchmarkGui` | `net10.0-browserwasm` | Uno Platform (WebAssembly) 版ブラウザー動作確認 GUI |
| `.NET: Launch Benchmarks (Console)` | `benchmarks/ApexPack.Benchmarks` | `net9.0` | コンソールベンチマーク / `--verify` / `--cli` / `--json` |
| `.NET: Refactoring Benchmarks` | `benchmarks/ApexPack.RefactoringBenchmarks` | `net11.0` | Generator とランタイムの最適化前後を測る専用ベンチマーク |
| `.NET: Launch BenchmarkGui (Desktop)` | `benchmarks/ApexPack.BenchmarkGui` | `net11.0-desktop` | Uno Platform (Skia Desktop) 版ベンチマーク・検証 GUI |
| `.NET: Launch BenchmarkGui (Browser)` | `benchmarks/ApexPack.BenchmarkGui` | `net11.0-browserwasm` | Uno Platform (WebAssembly) 版ブラウザー動作確認 GUI |
| `.NET: Launch Benchmarks (Console)` | `benchmarks/ApexPack.Benchmarks` | `net11.0` | コンソールベンチマーク / `--verify` / `--cli` / `--json` |

## 必要な SDK・環境

- `.NET 10 SDK` 以上（`ApexPack.BenchmarkGui` の `net10.0-desktop` / `net10.0-browserwasm` ビルドに必要）
- `.NET 11 SDK` 以上（`ApexPack.BenchmarkGui` の `net11.0-desktop` / `net11.0-browserwasm` および各ベンチマークの `net11.0` ビルドに必要）
- WebAssembly 実行パック（`Microsoft.NET.Runtime.WebAssembly.Sdk` / `wasm-tools`）
- `ApexPack.BenchmarkGui` は `Uno.Sdk/7.0.22` Single Project 構成のため、Desktop（Skia）と Browser（WebAssembly）を同一プロジェクトから起動できます。
- ブラウザー版はパフォーマンス計測値の比較ではなく動作確認用途です。既定で軽量な `Browser` プロファイルが選ばれ、1 シナリオ完了ごとに結果行と KPI サマリーが順次表示されます。`MemoryPack テスト比較` タブのテスト実行は Desktop 版のみで動作し、ブラウザー版では保存済み `upstream_report.json` の読み込み・絞り込み・詳細閲覧ができます。

## Visual Studio

`ApexPack.slnx` を開き、ベンチマークプロジェクトがアンロードされていないことを確認してから、ツールバーの起動メニューで上の名前を選びます。ソリューション エクスプローラーに `0/14 プロジェクト` と表示されている場合は、起動前に対象プロジェクトを再読み込みします。

Visual Studio 2022 17.11 以降の共有プロファイルはリポジトリ直下の `ApexPack.slnLaunch` にあり、`ApexPack.BenchmarkGui` の Desktop / Browser 切替は `benchmarks/ApexPack.BenchmarkGui/Properties/launchSettings.json` のプロファイル名（`DebugTarget`）で指定しています。

### 起動プロファイルが表示されない場合

1. `ApexPack.slnx` を開いていることを確認します。`ApexPack.slnLaunch` は開くプロジェクトではなく、ソリューションの横に置く共有設定です。
2. `Enable Multi-Project Launch Profiles` の設定が表示されるバージョンでは有効であることを確認します。
3. ソリューション エクスプローラーで、少なくとも起動するベンチマークプロジェクトを再読み込みします。ノード名に「アンロード済み」と表示されている間は、そのプロジェクトを起動できません。
4. まだ出ない場合は、Visual Studio を再起動してソリューションを開き直し、リポジトリ直下の `ApexPack.slnLaunch` が存在することを確認します。

## Visual Studio Code

リポジトリをワークスペースとして開き、実行とデバッグの構成メニューから同じ名前を選び、起動します（ベンチマーク計測時はデバッガーを付けない `Ctrl+F5` を推奨）。`.vscode/launch.json` が起動構成、`.vscode/tasks.json` が起動前に行う Release ビルドおよび WebAssembly 開発サーバー起動を定義します。

- `.NET: Launch BenchmarkGui (Desktop)`: `net10.0-desktop` を Release ビルドして `coreclr` デバッガーで起動します。
- `.NET: Launch BenchmarkGui (Browser)`: `net10.0-browserwasm` を Release ビルドして `http://localhost:5050` で WebAssembly ホストを起動し、ブラウザー（Edge）を開きます。
- `.NET: Launch BenchmarkGui (Desktop)`: `net11.0-desktop` を Release ビルドして `coreclr` デバッガーで起動します。
- `.NET: Launch BenchmarkGui (Browser)`: `net11.0-browserwasm` を Release ビルドして `http://localhost:5050` で WebAssembly ホストを起動し、ブラウザー（Edge）を開きます。

## CLI からの直接起動

```powershell
# Desktop (Skia)
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net10.0-desktop
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net11.0-desktop

# Browser (WebAssembly)
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net10.0-browserwasm
dotnet run --project benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj -c Release -f net11.0-browserwasm
```

プロジェクトの追加・削除・改名、ターゲットフレームワーク、起動名の変更時は、`ApexPack.slnLaunch`、`.vscode/launch.json`、`.vscode/tasks.json`、`AGENTS.md`、`docs/Debugging.md` を同時に更新します。
