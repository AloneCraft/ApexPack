# デバッグ起動

Visual Studio と Visual Studio Code の両方で、次の実行対象を選んで F5 で起動できます。構成名は両方の IDE で一致させています。

| 起動メニューの名前 | プロジェクト | 用途 |
| --- | --- | --- |
| `.NET: Refactoring Benchmarks` | `benchmarks/ApexPack.RefactoringBenchmarks` | Generator とランタイムの最適化前後を測る専用ベンチマーク |
| `.NET: Launch BenchmarkGui (WPF)` | `benchmarks/ApexPack.BenchmarkGui` | ベンチマーク結果を見る WPF GUI |
| `.NET: Launch Benchmarks (Console)` | `benchmarks/ApexPack.Benchmarks` | BenchmarkDotNet のコンソールベンチマーク |

## Visual Studio

`ApexPack.slnx` を開き、ベンチマークプロジェクトがアンロードされていないことを確認してから、ツールバーの起動メニューで上の名前を選びます。ソリューション エクスプローラーに `0/14 プロジェクト` と表示されている場合は、起動前に対象プロジェクトを再読み込みします。黄色いコンポーネント案内が出ている場合は、そこで提示される不足コンポーネントをインストールします。

Visual Studio 2022 17.11 以降の共有プロファイルはリポジトリ直下の `ApexPack.slnLaunch` にあります。Visual Studio のバージョンによっては、オプションのプレビュー機能から `Enable Multi-Project Launch Profiles` を有効にする必要があります。WPF GUI を使うには .NET デスクトップ開発コンポーネントと Windows ターゲット向け .NET SDK が必要です。

### 起動プロファイルが表示されない場合

1. `ApexPack.slnx` を開いていることを確認します。`ApexPack.slnLaunch` は開くプロジェクトではなく、ソリューションの横に置く共有設定です。
2. `Enable Multi-Project Launch Profiles` の設定が表示されるバージョンでは有効であることを確認します。Visual Studio 2026 18.12 の設定画面では場所や有効状態を未確認です。
3. ソリューション エクスプローラーで、少なくとも起動するベンチマークプロジェクトを再読み込みします。ノード名に「アンロード済み」と表示されている間は、そのプロジェクトを起動できません。
4. まだ出ない場合は、Visual Studioを再起動してソリューションを開き直し、リポジトリ直下の `ApexPack.slnLaunch` が存在することを確認します。

## Visual Studio Code

リポジトリをワークスペースとして開き、実行とデバッグの構成メニューから同じ名前を選び、F5 を押します。`.vscode/launch.json` が起動構成、`.vscode/tasks.json` が F5 の前に行う Debug ビルドを定義します。.NET SDK と、WPF GUI を起動する場合は Windows 対応の .NET SDK が必要です。

各 IDE の設定は Debug 構成を使います。ターゲットフレームワークは、コンソールとリファクタリングベンチマークが `net9.0`、WPF GUI が `net9.0-windows` です。実行に必要な参照プロジェクトは各 `.csproj` からビルドされます。

プロジェクトの追加・削除・改名、ターゲットフレームワーク、起動名の変更時は、Visual Studio の `.slnLaunch` と VS Code の `launch.json`・`tasks.json` を同時に更新します。
