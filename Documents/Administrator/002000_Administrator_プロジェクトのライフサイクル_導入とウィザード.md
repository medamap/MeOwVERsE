# 002000 導入とウィザード

導入では、まず道具本体、Git、利用する Worker の実行環境と認証、installation DB の boss を準備します。ソースからの導入方法と `kk` のシェル関数は [README](../../README.md) にあります。この巻の `kk` はその CLI を指します。例のパス、Actor ID、返却 ID は実際の値に置き換えます。

初期化には目的と配置を記した plan JSON を使います。キーは `local_path` のような snake_case（単語を小文字と underscore でつなぐ形式）です。[初期化の全 plan 例](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md)で各値を準備してください。秘密情報は plan に書きません。

```sh
kk --registry-db /work/installation.db --actor boss --json project init --plan /work/plan.json
```

この開始操作は、計画の登録と最初の提示までです。まだ remote 作成や clone は行いません。出力の `initialization.id` と `presentation.event_id` を保存します。ウィザードは Remote → Clone → Submodule → Datastore → MewMew → Branches の6段です。各段について人間が提示を読み、次の二つを順に実行します。

```sh
kk --registry-db /work/installation.db --actor boss --json project approve PRESENTATION-ID --result 'この段の配置と実行内容を確認した' --decision approve
kk --registry-db /work/installation.db --actor boss --json project init --resume INITIALIZATION-ID
```

1回の承認はその提示に対するものです。未承認や reject の段は進めず、失敗したら同じ初期化 ID の保存状態と実ファイルを調べます。最後が `step=complete`、`presentation=null` になると project root に `.meowverse/project.json` が自動作成されます。root またはその配下から実行し、marker の project_id を登録簿の datastore に解決して project.db を使います。既存登録案件は `kk --registry-db /work/installation.db --actor boss project mark --project-id PROJECT-ID --root /absolute/project-root` で marker を作成します。登録簿は directory・台帳で、`project switch` は legacy・情報用です。案件外では `--project <id>` または明示 DB を使い、boss 以外の Actor もプロジェクト側に登録します。

既存リポジトリを使う場合は、開始時に `--existing` を加えます。既存 LocalPath は `.git` のあるリポジトリで、origin と plan の remote が等価であることが必要です。この経路は remote の存在検証を行い、remote 作成、clone、push をしません。既存の履歴と origin を保持します。本体自身を取り込む自己ホスティングはこの対応範囲外です。

Branches 段は作業ツリーを検査します。ウィザード由来の許容変更以外に利用者の変更や未追跡ファイルがあると停止するので、勝手に削除せず整理して再開します。検査後に必要な初期化ファイルを commit し、不足する戦略上の main／develop を作って develop に切り替えます。初期化済み DB に bootstrap を再実行する運用は避けます。

根拠: [CLI](../../src/Cli/Program.cs)、[運用手順の既存取り込み](../../docs/operations.md#既存プロジェクトの取り込みproject-init---existing)、[初期化手順](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md)。
