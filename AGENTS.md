# ApexPack リポジトリ規約

作業開始前に `G:\AI\Skills\AI_RULES.md` と、そこから案内される段階別検証規約を読む。プロジェクトのデバッグ起動手順と受入条件は [docs/Debugging.md](docs/Debugging.md) と [リファクタリング仕様書](docs/refactoring-designs/20261202-apexpack-refactoring.md) を正本とする。

## IDE のデバッグ起動を揃える不変条件

- Visual Studio と Visual Studio Code の起動メニューに、対応する実行対象を同じ表示名で用意する。
- 現在の対象は `.NET: Refactoring Benchmarks`、`.NET: Launch BenchmarkGui (Desktop)`、`.NET: Launch BenchmarkGui (Browser)`、`.NET: Launch Benchmarks (Console)`、`.NET: Launch GitHub Pages (Static HTML)` の5つと、サンプルの `.NET: Sample <名前>`（`docs/examples` の `.cs` ごとに1つ。いまは7つ）。選択後に Release 構成で起動できるようにする。
- 表示名、プロジェクトパス、構成、ターゲットフレームワークを両 IDE で一致させ、IDE 個人設定やマシン固有の絶対パスに依存させない。
- 実行対象・プロジェクトパス・ターゲットフレームワーク・起動名を変更したときは `ApexPack.slnLaunch`、`.vscode/launch.json`、`.vscode/tasks.json`、[docs/Debugging.md](docs/Debugging.md) を同時に更新し、両 IDE の一覧を照合する。

## ドキュメントページの不変条件

- ドキュメントページ（[docs/index.html](docs/index.html) および DocFX で生成する全 HTML ページ）には、ページの更新日時を必ず表示する（[tools/Build-GitHubPages.ps1](tools/Build-GitHubPages.ps1) でビルド時に自動埋め込みする）。
