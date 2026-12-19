# CLI-VERSION-1 指示書（kk version の版表示を実バージョンへ）

現状、`kk version` は固定文字列 `"0.1.0"` を返す（`src/Cli/Program.cs` の version 動詞が直書き）。プロジェクトファイル `src/Cli/MeOwVERsE.Cli.csproj` の `<Version>` も `0.1.0` のままで、現在のリリース v1.1.3 と一致していない。版の定義をプロジェクトファイル1か所に寄せ、CLI はそこから読む形にする。

## 実装内容

1. `src/Cli/MeOwVERsE.Cli.csproj` の `<Version>` を `1.1.3` に変更する。
2. `src/Cli/Program.cs` の version 動詞は、CLI アセンブリの InformationalVersion を読み、`+` 以降のサフィックス（コミットハッシュ等）があれば取り除いて出力する。出力は `{"version":"1.1.3"}` の形で、プロジェクトファイルの `<Version>` と完全一致すること。Program.cs に版番号のリテラルを残さないこと。
3. `tests/MeOwVERsE.Tests.E2E/ProjectDiscoveryTests.cs`（397行目付近）の version 応答の期待値を `"0.1.0"` から `"1.1.3"` へ更新する。
4. ワーカー報告を `docs/instructions/VERSION-1_worker-report.md` に書く（変更ファイル、ビルド結果、実際に実行した `version` の出力、C# スイート3種の結果）。このファイルの作成が完了条件。

## 受け入れ条件（機械判定）

- `dotnet build src/Cli/MeOwVERsE.Cli.csproj -c Release` が成功する。
- ビルドした CLI で `version` を実行すると `{"version":"1.1.3"}` が出る。
- `src/Cli` と `tests`（obj／bin を除く）に文字列 `0.1.0` が残っていない。
- C# スイート3種（tests/MeOwVERsE.Tests.Domain、tests/MeOwVERsE.Tests.Contract、tests/MeOwVERsE.Tests.E2E）が全件合格する。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。
- リポジトリ外のパスへは一切ツールを使わないこと。
- 検証用コードはリポジトリ内の tests/ か tools/ に置くこと。リポジトリ外に調査用コードを作らないこと。
- commit / push / merge はしないこと。`~/.local/bin` への再配置（再デプロイ）もしないこと。
- 変更してよいのは上記1〜3のファイルとワーカー報告だけ。それ以外に変更が要る場合は、推測で広げずワーカー報告に未決として書くこと。
