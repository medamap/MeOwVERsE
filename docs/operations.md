# 運用手順（実装済みの操作）

この文書は KKT-0603 時点の実装を辿る入口。設計上の操作名と実 CLI のサブコマンド名を混同しない。`kk` は [README](../README.md) のシェル関数を使う。以下の例は bash/zsh 用で、`<...>` は実値に置換する表記である。

## 対象と役割の確認

毎回、対象の DB・workspace・MewMew と Active な Actor ID を確認する。例の全操作には次を明示するか、README の `MEOWVERSE_DB` / `MEOWVERSE_WORKSPACE` / `MEOWVERSE_MEW_MEW` を設定する。

```text
kk --db <project-db> --workspace <project-root> --mew-mew <project-root>/MewMew --actor <actual-actor> --json <command>
```

初期化は installation DB の `--registry-db` を使い、6段の承認・実行が完了したプロジェクトだけを `project switch` で選択できる。実際の保存先は plan の datastore 配下。`.mewmew` 自動探索による既定 DB は `.mewmew/project.db` なので、カスタム配置では上記の明示指定を使う。

- boss は人間。発行承認、委任、最終受理を判断する。Actor 名の指定は OS 認証ではなく、AI による boss の名乗りを許可する仕組みではない。
- auditor は Active + `top-level` タグの Actor で相談口を使う。worker の起動は operator に渡す。
- operator は承認済み指示、担当 worker とモデル、証拠と返り値を確認する。CLI/API worker は別途登録・認証済み probe が必要。bootstrap の manual operator は worker の代わりにならない。
- プロジェクト初期化が引き継ぐ Actor は boss のみ。その他はプロジェクト DB に `RegistryService.RegisterActor` / `UpdateProbe` / `SetState` 等のサービス API で登録する。既設 DB に bootstrap を再実行しない。

## 既存プロジェクトの取り込み（project init --existing）

既存 checkout を維持して初期化する場合は、plan JSON の LocalPath を既存ディレクトリにして次を実行する。新規作成の `project init --plan` は既存パスを引き続き拒否する。

```text
kk --registry-db <installation-db> --actor <actual-boss> --json project init --plan <plan.json> --existing
```

前提は LocalPath に `.git` がある Git repository で、origin が plan の RemoteUrl と一致すること。HTTPS・`git@host:path`・`ssh://` はスキームと認証情報、末尾 `.git`・`/` を除き、host の大文字小文字を無視して等価比較する。repository path の大文字小文字は区別する。RemoteUrl は既存の HTTPS remote またはローカル絶対パスの bare repository を指定し、Remote 段は存在検証だけを行う。remote の作成、clone、push は行わない。

未初期化の checkout だけを受け付ける。`<LocalPath>/<Datastore>/project.db` または `<LocalPath>/MewMew/project-plan.md` が既にある場合は開始を拒否する。開始後の再開時にも既存 project-plan.md の内容が plan.Prompt と違えば上書きを拒否する。同じ内容なら保持する。origin と FrameworkUrl が等価な自己ホスティングは INIT-EXISTING の対象外。

Remote → Clone → Submodule → Datastore → MewMew → Branches の各段は従来どおり Present → 人間 boss の `project approve <presentation> --result <text> --decision approve` → `project init --resume <id>` で進む。承認は一段ごとに必要。

Branches 段は `git status --porcelain` を検査し、ウィザード由来の変更だけを許容する。許容する未追跡パスは plan の datastore、`MewMew`、`ContextFiles`、`.context-generations` のそのもの／配下。staged の変更は `.gitmodules` と `MeOwVERsE`（その配下を含む）だけを許容し、同じパスに未 staged の変更があれば拒否する。それ以外のユーザ変更や未追跡ファイル（例 `memo.txt`）があれば `.gitignore`・index・ブランチ・HEAD を変更せず停止する。ユーザ変更を確認・整理してから再開する。前段の submodule 追加や生成物を手作業で commit / exclude する必要はない。検査後に初期化用 `.gitignore` を冪等追記し、`.gitignore`・`.gitmodules`・`MeOwVERsE` だけを add して差分時のみ commit、不足している戦略上の main / develop を作成して develop に切り替える。`.context-generations/` は ignore block に追加せず commit 対象にも含めない。既存ブランチの履歴は保持する。

## 監査の進め方

1. `pull_context` で `00_purpose.md`、`10_status.md`、`20_decisions.md`、`30_open_items.md`、`40_next.md`、`50_memory.md` を読む。生成時刻だけでなく最終イベント ID・連番と全ファイルのスタンプを照合する。イベントが進んだら再取得する。
2. 対象チケットの指示、依存、レポート、claims と検証結果、実測証拠、判定履歴、手動操作を照合する。`show <ticket>` は sessions / reports / verdicts / events 等を返す。`doctor` も併用する。
3. 指示案は `propose_instruction`。boss が `resolve_proposal` で承認した Registered の提案だけを、operator が `generate_prompt` で生成して実行へ渡す。
4. 通常の流れは `new → ready → in_progress → processed → in_review → accepted`。`ready` は依存等の制約を満たす必要がある。worker の `spawn` は完了を待ち、`report --file ... --claims ...` が本文保存・検証・processed 更新を担う。`review` は検証の完了後に Stage1 Accept を記録して in_review へ進める。検証完了と全 claims の一致は別なので、返された `verified` と各不一致を読む。
5. auditor は `submit_verdict` に根拠・実 model・実 session を付ける。accept は in_review を維持する。reject には reason_code と reason_location を付ける。reverse は元 verdict の UUID を `reverses` に指定した追記で行い、過去の判定を書き換えない。CLI の `verdict --result` は accept/reject/fail のみ。
6. boss の `accept` が最終受理。委任利用時も最終監査 Accept が必要。署名・ハッシュ連鎖と登録成功の返り値を保存する。

相談口の実呼び出しは [JSON アダプター](../distribution/skill-pack-v1/README.md) を使う。`kk pull_context` 等のコマンドはない。[auditor](../distribution/skill-pack-v1/skills/meowverse-auditor/SKILL.md) と [operator](../distribution/skill-pack-v1/skills/meowverse-operator/SKILL.md) に入力例、claims の型、証拠の保存と第二監査者への受け渡しがある。ソース版では同 README の host を使う。バイナリ版では `skill-pack/MeOwVERsE.SkillPack <request.json>` に同じ要求ファイルを渡す。

### 差し戻し・中断・例外

`resume <ticket>` は rejected / interrupted から、DB に保存した external_session_id を再利用する。差し戻しと報告の参照を再開文脈に含む。推測 ID や `--last` を使わない。`interrupt <ticket>` は別 CLI から待機中の実行へ中断要求を送る。モデル変更や force でエラーを隠さない。

表外の状態修復には boss の理由付き `force-grant --reason ...` が発行する一回限りの承認、または範囲の合う有効な委任を使う。`force <ticket> --to <state> --reason <reason> --auth <authorization-id>` は理由と承認者・実行者を記録する。

## Handoff と理解度確認

```text
kk <共通指定> handoff <ticket> --output <new-absolute-directory>
kk <新担当の共通指定> handoff-confirm <directory> --session <new-session> --summary '<目的・原則・再開点の実際の要約>'
kk <新担当の共通指定> handoff-status <directory> --session <new-session>
```

出力先は未存在にする。実在する指示書と参照アーカイブが必要。新担当は handoff.md、manifest.json、全6文脈、instruction.md、archive-reference.txt と参照先を読み、DB の実状態と照合する。生成イベントに対応する manifest hash と必要ファイルのハッシュは本体が検査する。

理解度確認の正本は events の `HandoffConfirmed`。パッケージ・Actor・新 session を結び、Memory に別記録を作らない（[MV6 §2.5](MeOwVERsE_MV6_Nyajesty機能定義.md)）。`confirmed` と `audit_ready` を確認し、新しい手動操作や `audit_events_without_confirmation` があれば調べる。同じ Actor の別 session の確認を流用しない。API は要約を自動採点せず、確認前の監査を全経路で強制拒否するものでもないため、運用として監査前に照合する。

理解度確認は DB 上の手動操作の確認解除とは独立。Nyajesty の Doctor で内容を確認して acknowledge すると、確認者・UTC 時刻・`ManualOperationAcknowledged` が残り、文脈とボードの未確認表示が解除される。CLI に acknowledge コマンドはない。

## 委任

boss だけが包括委任を発行・取消できる。プロジェクトの正規化パス、任意のマイルストン、操作、期限が範囲となる。日時期限かマイルストン完了期限が必須。有効な同じ委任は範囲内で再利用できる。

```text
kk <boss の共通指定> delegation grant --milestone DM6 --operations acceptance,force,push,merge,rollback --reason '実際の委任理由'
kk <共通指定> delegation list
kk <共通指定> accept <ticket> --reason '根拠' --auth <delegation-id>
kk <boss の共通指定> delegation revoke <delegation-id>
```

対象操作は acceptance / force / push / merge / rollback のみ。契約・課金・購入等は対象外。期限ちょうどから無効になり、取消・期限切れ・マイルストン終了で終了する。操作時に実行 Actor と発行 boss の Active 状態、範囲・期限を再検証し、イベント等に委任 ID を残す。ContextFiles とボードにも有効な委任を表示する。通常の一回限りの承認と混同しない。

## マイルストンのロールバック

事前に対象マイルストンのブランチを checkout し、作業ツリーを clean にする。復元先は HEAD の祖先コミット。`rollback` と `force` の両方を許可した有効な委任が必要。

```text
kk <共通指定> rollback <milestone> --target <ancestor-commit> --auth <delegation-id> --what '失敗内容' --why '原因' --avoidance '次回の回避策'
```

本体は high MemoryItem・失敗経験・rollback intent を先に同一 DB トランザクションで保存し、保存後に Git restore と新規 commit でコードを復元する。履歴を残し、push は行わない。成功時は対象マイルストンのチケットを必要な force 補償で ready へ戻し、既存判定・イベントは残す。失敗経験は以後の ContextFiles・指示・spawn/resume の文脈にも入る。

Git 失敗時は失敗記録を残し、チケットを補償済みとは扱わない。Git と SQLite は一体のトランザクションではない。終端のない intent が残ると重複実行は拒否される。rollback ID、Git の HEAD/index/worktree、イベント、Memory の source_ref を照合し、実結果を確定してから復旧を判断する。自動解除・自動再実行はない。VCS push/merge も未終端 intent を調べてから判断する。

## Doctor とローカル UI

```sh
kk --actor operator --json doctor
# ソース版の UI 起動例（README の環境変数を設定済み）
dotnet "$MEOWVERSE_SOURCE/src/Host/bin/Release/net10.0/MeOwVERsE.Host.dll" \
  --db "$MEOWVERSE_DB" --workspace "$MEOWVERSE_WORKSPACE" --mew-mew "$MEOWVERSE_MEW_MEW" --port 5044
```

バイナリ版は `host/MeOwVERsE.Host` に同じ引数を渡す。`http://localhost:5044/` でボードを開く。外部公開用サーバーではない。

Doctor は文脈・DB・参照ファイルの整合、孤児、CLI probe、滞留、未確認の手動操作、未終端 intent、委任・節目等の検査結果を返す。CLI の `doctor` は read-only で、移行・文脈再生成・ファイル修復・孤児削除・委任の再評価・intent の補完を行わない。終了0は診断処理の成功であり、指摘0件という意味ではない。severity / code / evidence と個々の所見を読む。文脈は `context` または相談パネルで再生成し、再診断する。手動操作の確認は内容を読んでから行う。

## ContextFiles 世代の明示 GC

`kk context gc --actor <登録済みactor>` は旧世代だけを明示的に整理する。
自動削除は行わず、doctor も読み取り専用のまま維持する。先に
`kk context gc --actor <登録済みactor> --dry-run` で保持・削除予定一覧を確認できる。
`--dry-run` は trash を含め削除せず、監査イベントも追加しない。

保持条件は current symlink の参照先、最新 `--keep` 件（既定 5、最小 1）、
最終更新から `--min-age-hours` 時間未満（既定 24）のいずれか。
生成順は storage のディレクトリ作成時刻 UTC の降順、同時刻は名前の ordinal 降順。
最終更新にはディレクトリと内部ファイルの更新時刻の最大値を使う。
`--min-age-hours 0` を明示すると時間の保護を無効化する。
この猶予は symlink 解決済みの読み手への時間的余裕であり、読み手が絶対にいないことの証明ではない。
長時間利用する読み手がいる場合は猶予を延ばすか、GC をその読み取り終了後に実行する。

GC は公開と同じ `.context-generations/.lock`（FileShare.None）を保持し、
領域を全検査してから、前回の trash を回収し、対象世代を
`.gc-trash-<id>-<ticks>` へ rename して再帰削除する。
途中で停止しても本名の世代が部分削除状態になることはない。
doctor の Warning `context-gc-trash-leftover` は次回の明示 GC で回収する。
未知の項目、世代を装った symlink、内部の symlink やサブディレクトリがあれば、
何も削除せず対象パスを報告して停止する。symlink 自体や `.lock` は削除しない。

成功した実行は ticket_id=NULL の workspace イベント `ContextGenerationsPruned`
（DB 上の event_kind は `context_generations_pruned`）を events に追記する。
actor と時刻、保持・削除した世代 ID、回収した trash 名を記録する。
`payload_json` の Reason は実行結果の JSON。削除と DB 追記は別資源のため、
削除後のプロセス停止や DB 書込み失敗では完了イベントが残らない場合がある。
DB 追記失敗はコマンドを失敗にし、残った trash は doctor と次回 GC で確認・回収できる。
