# 999000 ワーカー向けコマンド・オプション詳細

2026年11月21日の本枝の Program.cs、サービス実装、Release ビルドの help を照合しています。`kk` は [README のソース版シェル関数](../../README.md)又は導入済み CLI です。以下の ID・パス・Actor・本文は実値へ置き換えます。`kk --help` と各コマンドの `--help` はプロジェクトや Actor の設定前でも利用できます。

## 共通指定 — 対象を取り違えない

この付録では、次の環境変数を正しい対象へ設定したものとします。`worker` も実際の登録 ID に置き換えます。未確認の DB を作って帳尻を合わせず、Operator から対象を受け取ってください。

```sh
export MEOWVERSE_DB=/absolute/path/to/project/datastore/project.db
export MEOWVERSE_WORKSPACE=/absolute/path/to/project
export MEOWVERSE_MEW_MEW="$MEOWVERSE_WORKSPACE/MewMew"
kk --actor worker --json show KKT-0123
```

- `--db <path>` は対象プロジェクトの DB を明示します。省略時は `MEOWVERSE_DB` です。複数の checkout を使うときは明示すると取り違えを減らせます。作業先と検証先が同じプロジェクトか確かめます。
- `--registry-db <path>` は installation DB（初期化と保存先の台帳）です。明示した絶対パス、`MEOWVERSE_REGISTRY_DB`、既定 `~/.local/share/meowverse/installation.db` の順です。通常操作の対象は明示 `--db` / `MEOWVERSE_DB` → 最寄りの `.meowverse/project.json` → `--project <id>` と登録簿の順で、決まらなければ案内エラーです。`project switch` は legacy・情報用です。渡された対象の root と ID を確認し、登録簿なしの旧 `.mewmew` 探索は互換経路として扱います。
- `--workspace <dir>` は検証と作業の基準ディレクトリです。省略時は `MEOWVERSE_WORKSPACE`、root marker または `--project` の情報、自動探索で補い、いずれもなければ cwd（現在地）を使います。別 checkout へ向けたまま claims を検証しないようにします。
- `--mew-mew <dir>` は指示・報告の置き場です。省略時は `MEOWVERSE_MEW_MEW`、root marker または `--project` の情報や探索で補います。相対指定は workspace 基準です。補完がなければ workspace 下の `.mewmew` になります。プロジェクトの実配置に合わせ、見た目の名前だけで決めません。
- 互換経路では不足パスを補います。登録簿なしの旧探索では、現在地から親へ `.mewmew` ディレクトリのある最寄りルートを探索して補います。探索時の DB は `.mewmew/project.db`、workspace はそのルート、文書置き場は `MewMew/`。明示指定・環境変数・root marker または `--project` の情報を優先し、カスタム配置では3つを明示します。DB が最後まで決まらなければ通常操作は失敗します。
- `--actor <id>` はこの付録の通常操作で必須です。環境変数による既定 Actor はありません。Active（有効）な登録済み非 system Actor を使います。ID を指定することは OS 認証や boss 権限の取得ではありません。他人の ID を借りて進めません。
- `--json` は既定では付かない値なしフラグで、機械処理向け JSON を返します。通常表示でも JSON になる操作があるので、見た目だけで成功を判定しません。失敗時は終了コード1と `code / kind / message / details` を確認します。
- `--help`（`-h`）は使い方を表示する値なしフラグです。必須項目と CLI 既定値を確かめるときに使います。サービス側の状態・種別条件までは help に出ないため、以下の説明も読みます。

`--fake-script`／`--fake-scenario` は検証用 worker、`--git-cli`／`--github-cli`／`--gitlab-cli` は VCS 連携の指定です。この巻の通常操作には不要です。[Operator の共通指定](../Operator/999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)へ譲り、Fake の成功を実 worker の成果として使いません。

## progress — 作業中の状況を返す

```sh
kk --actor worker progress KKT-0123 --percent 42 --note '[42%] 設定画面の修正中。保存後の再表示は未確認'
```

- 位置引数のチケット ID は必須です。既定の対象はなく、in_progress の自分の仕事を指定します。Active な登録済み非 system Actor が送信でき、実装は担当者との同一性や boss 権限を必須にしていません。だからこそ担当以外の進捗を自分の測定として送りません。
- `--percent <int>` は必須で、0〜100の整数です。完了の見積もりを伝えます。真偽や単調増加は機械検証せず、数値が下がることも許されます。100を送っても processed や accepted には進みません。
- `--note <string>` は必須で、空白だけではない1〜500文字です。今行っていること、未確認のことを具体的に一行で書きます。gout の場合は問題・所感・現在の状態も含めます。秘密情報やキーを書きません。

完了時の progress は `report` の前に実行します。wind の設定を変えることは報告そのものではありません。頻度は [着手から報告まで](002000_Worker_作業の流れ_着手から報告まで.md)、設定と表示の道筋は [Operator の進捗報告](../Operator/002001_Operator_チケットの回し方_進捗報告の作法.md)を参照します。

## report — 本文と主張を登録する

```sh
kk --actor worker --json report KKT-0123 --file /work/results/report.md --claims /work/results/claims.json
```

- 位置引数 ID は必須で、対象は in_progress のチケットです。別チケットや既に processed の仕事へ同じ報告を送って状態を整えません。
- `--file <path>` は必須の報告本文ファイルです。CLI は内容を MewMew の `Reports/<ticket>/<生成ID>.md` へコピーし、登録時に採取します。指定先へ書き出すオプションではありません。入力ファイルの相対パスは CLI の現在地基準なので、取り違えを防ぐには例のように絶対パスを使います。
- `--claims <path>` は機械可読 JSON 配列の入力ファイルです。CLI では省略可で既定 null、内部では空配列です。ただしサービスは **survey／question 以外では空 claims を拒否**します。document を含む他種別では少なくとも一つ、成果と対応する主張を用意します。入力 claims ファイル自体の相対パスも現在地基準です。

claims の `path` は workspace 内の証拠を指します。入力ファイルのパスや、報告本文の MewMew 相対参照とは基準が異なります。最小例は次のとおりです。実物を確認してから作ります。

```json
[
  {"kind":"file_exists","path":"evidence/build.txt","expected":true}
]
```

主張の種類は次の5つです。入力型は [Verification の定義](../../src/KittenKitten/Verification/Domain/Verification.cs)を正本にします。

| kind | 入力と確かめること |
|---|---|
| file_exists | `path` と `expected`（省略時 true）でファイルの存在を照合します。内容やテスト成功の証明にはなりません。 |
| line_count | `path` と整数 `expected` で行数を照合します。期待値は実測に基づけます。 |
| file_hash | `path` と `expected_sha256` で SHA-256（内容から計算する識別値）を照合します。期待値の出所は本文に残します。 |
| set_equals | `path`、`source`（directory_entries 又は file_lines）、文字列配列 `expected` で集合を照合します。名簿のように不足・余分を確認するときに使います。 |
| command_rerun | `command_ref` と整数 `expected_exit_code` で、あらかじめ許可されたコマンドを再実行して照合します。任意のシェル本文を書く欄ではありません。 |

本枝の CLI の検証サービス登録には CommandTemplate の許可設定がなく、`command_rerun` に任意の参照を渡しても `Command is not allowed.` の不一致になります。テストを自動再実行できると期待せず、自分で実行したログと、そのログが示す範囲を報告します。許可リストを指定する CLI オプションもありません。

本文保存・検証・processed への更新が済むと、`report`、`verifications`、`verified`、`action_token`、`archive`、`archive_warning` が返ります。検証が完了することと全 claims が一致することは別です。不一致を読んでそのまま伝え、processed を受理済みと呼びません。

自動アーカイブは確定後に試みます。警告があっても登録成功済みなら、report を繰り返さず token と files を Operator へ渡します。入力 claims ファイルの書式や、主張が参照するファイル、任意成果物全部が自動保存されるわけではありません。[保全の説明](../Administrator/004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md)へつなぎます。

## show — 自分のチケットの実状態を読む

```sh
kk --actor worker --json show KKT-0123
```

位置引数 ID は必須で、固有のオプションや既定の対象はありません。指示参照と担当、関係、sessions、reports と検証、verdicts、events、vcs_links、force_operations を返します。着手前の対象確認、報告後の保存確認、差し戻し理由の確認に使います。セッション履歴の `session_id` は起動ごとの試行 ID、`external_session_pk` は外部会話の本体 ID、`external_session_id` は外部ツールが返した会話 ID、`attempt_no` は試行番号です。相互に取り違えず、推測で補いません。

show 自体はチケットの状態を進めません。ただし通常 CLI の起動処理まで含めて完全な read-only（書込みなし）を保証するコマンドではありません。通常起動には実行復旧や委任の照合が関わるため、未知の DB で試しません。

## context — 全6文脈を再生成する

```sh
kk --actor worker context
```

固有の引数・オプションはありません。自分のチケットだけを抽出する操作ではなく、対象プロジェクトの ContextFiles を再生成します。生成先の6文書を読み、生成時刻と最終イベント ID・連番の stamp を確認します。

| ファイル | 読む内容 |
|---|---|
| 00_purpose.md | 目的・原則。 |
| 10_status.md | 現在の状態。 |
| 20_decisions.md | 決定済みのこと。 |
| 30_open_items.md | 未解決事項と失敗経験。 |
| 40_next.md | 次の行動。 |
| 50_memory.md | 引き継ぐ記憶。 |

読むだけの操作ではなく生成ファイルを更新します。生成物の直接編集を正本の更新として扱いません。古い生成物を削除する `context gc` は保全の担当へ渡します。CLI に `pull_context` というコマンドはなく、その名前は相談口の API です。

## prompt — 指示と関連文脈をまとめて確認する

```sh
kk --actor worker --json prompt KKT-0123
```

位置引数 ID は必須で、固有オプションはありません。Active な非 system Actor が、非空の指示書、requires_info 先の最新報告、全6文脈を組み立てます。通常出力は単一コードブロック、JSON では `ticket_id / instruction_ref / context_stamp / text` を返し、text が本文です。参照されたファイルが欠けていれば部分本文で続行せず失敗します。

指示の読み直しに役立ちますが、ContextFiles を再生成するので単なるファイル表示ではありません。チケットの状態遷移・イベント追記、提案承認、generated_prompts 行の保存は行いません。承認済み proposal UUID から生成する JSON アダプターの `generate_prompt` とは別です。CLI に `generate_prompt` というコマンドはありません。出力を得たことを、追加作業の承認と解釈しないでください。

## 他の席へ渡す操作

起動の spawn、同じ会話の resume、停止要求の interrupt、保留や復旧は [Operator 付録](../Operator/999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)へ渡します。review は Operator の一次確認、verdict は最終監査、accept は最終受理です。Worker が自分の報告の判定を代行しません。委任・force・merge・push・rollback は [Administrator 付録](../Administrator/999000_Administrator_Appendix_監査者向けコマンド・オプション詳細.md)の領域です。

根拠: [Program.cs](../../src/Cli/Program.cs)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[VerificationService](../../src/KittenKitten/Verification/Application/VerificationService.cs)、[検証サービス登録](../../src/KittenKitten/Verification/Application/DependencyInjection.cs)、[CommandRerunVerifier](../../src/KittenKitten/Verification/Infrastructure/CommandRerunVerifier.cs)、[ProgressService](../../src/KittenKitten/Core/Application/ProgressService.cs)、[運用手順](../../docs/operations.md)。
