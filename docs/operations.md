# 運用手順（実装済みの操作）

この文書は現行スキーマ 27（2026-12-05、v1.1.2）時点の実装を辿る入口。初版は schema 0019（2026-11-15、DOCS-RECONCILE）で、その後の追加機能（staging 領域、手動セッションの intent 処分、エラー分類の永続化ほか）を追記してある。設計上の操作名と実 CLI のサブコマンド名を混同しない。`kk` は [README](../README.md) のシェル関数を使う。以下の例は bash/zsh 用で、`<...>` は実値に置換する表記である。

## 対象と役割の確認

毎回、対象の DB・workspace・MewMew と Active な Actor ID を確認する。例の全操作には次を明示するか、README の `MEOWVERSE_DB` / `MEOWVERSE_WORKSPACE` / `MEOWVERSE_MEW_MEW` を設定する。

```text
kk --db <project-db> --workspace <project-root> --mew-mew <project-root>/MewMew --actor <actual-actor> --json <command>
```

初期化は installation DB（既定 `~/.local/share/meowverse/installation.db`、`--registry-db`、次いで `MEOWVERSE_REGISTRY_DB` が優先）を使う。6段の承認・実行が完了すると project root に `.meowverse/project.json` が自動作成される。既存登録案件は `kk --actor <actual-boss> project mark --project-id <id> --root <project-root>` で marker を作る。通常操作の対象は明示 `--db` / `MEOWVERSE_DB` → 最寄りの root marker → `--project <id>` と登録簿の順で解決し、未解決なら案内エラーとなる。登録簿は directory・台帳であり、`project switch` と list の `selected` は最後の switch を示す legacy・情報用で、対象解決には使わない。実際の DB は plan の datastore 配下。登録簿なしでは旧 `.mewmew/project.db` 探索の互換経路も残る。

- boss は人間。発行承認、委任、最終受理を判断する。Actor 名の指定は OS 認証ではなく、AI による boss の名乗りを許可する仕組みではない。
- auditor は Active + `top-level` タグの Actor で相談口を使う。worker の起動は operator に渡す。
- operator は承認済み指示、担当 worker とモデル、証拠と返り値を確認する。CLI/API worker は別途登録・認証済み probe が必要。bootstrap の manual operator は worker の代わりにならない。
- `system:zipdekure` は migration 0018 が登録する自動イベント主体。通常の Registry API で登録・変更せず、担当・worker・判定・boss・委任等の操作主体には使わない。
- プロジェクト初期化が引き継ぐ Actor は boss のみ。その他はプロジェクト DB に `RegistryService.RegisterActor` / `UpdateProbe` / `SetState` 等のサービス API で登録する。既設 DB に bootstrap を再実行しない。

### CLI JSON エラー形式（ERROR-DTO、v1.1 への移行）

`--json` でコマンドが失敗したときの stdout は、従来の `{ "error": "message" }` から
`{ "code": "cli_failed", "kind": "unknown", "message": "--db requires a value.", "details": null }`
という統一 DTO に変更した。これは意図的な wire の破壊的変更。
外部スクリプトで `.error` を読んでいた場合は `.message` に移行し、分岐には `.code` と `.kind` を使う。
DTO の外側に `error` キーはない。通常モードは stderr へエラーを出し、終了コードは従来どおり。
必須オプション・位置引数の不足、未知のオプション、型変換失敗は `cli_failed / unknown` とし、
`message` に対象の引数名と必要条件を含める。通常モードの stderr にも同じメッセージを出し、終了コードは1。
引数のバインド失敗では DB の作成・マイグレーション・委任の照合を行わない。
サービス内の `ArgumentException`（派生型を含む）も既存どおり `cli_failed / unknown` に対応する。
予期しない失敗は両モードで `An unexpected error occurred.` とし、内部情報やスタックトレースを公開しない。

`kind` は adapter と共通の `auth / quota / context / model_unavailable / network / sandbox / unknown`。
例外からの完全な対応表は [MV5 §1.1](MeOwVERsE_MV5_プロトコル設計.md#11-統一エラー-dtoerror-dto実装済み) を参照。
既存 adapter エラーは `code`、`kind`、`message`、証拠を保持し、文脈がないエラーの `details` は `null`。
`probe` / `actor probe` の成功応答に含まれる診断用 `error` は引き続きネストした DTO（または null）であり、
プローブ診断が返れば終了コード0という既存動作を維持する。
MCP ツール失敗も `isError: true` の text content に同じ DTO の JSON を返す。

### エラー分類とセッション記録

失敗した CLI 実行の分類は `error-patterns.json`（Cli の出力先 Infrastructure 配下、版数つきアーティファクト）が正本である。CliErrorClassifier が失敗した実行の stdout＋stderr にパターンを照合して `ErrorKind`（`auth` / `quota` / `context` / `model_unavailable` / `network` / `sandbox` / `unknown`）を決め、分類の根拠となった出力は evidence として保持する。`error_kind` はセッション記録に保存され、`show` で読み戻せる。

`model_unavailable` は特定アダプタ固有の分類ではない。指定したモデルが、その実行に使われたアダプタで使えないときに付く。たとえば Codex アダプタ経由で MiniMax のモデルを指定すると、モデルの不一致がこの分類になる。spawn が即時にこの分類で失敗したら、アダプタ自体の故障より先に actor とモデルの組み合わせを疑うこと。

SESS-ERR-1（v1.1.2）で、保存値の読み取りは保存値と enum メンバー名の両方をアンダースコア除去＋大文字小文字無視で照合する形に直した。`model_unavailable` を含む全ての `ErrorKind` 値が保存・読み戻しを往復できる。


## プローブと指示パッケージ

```sh
kk --actor boss probe <worker>
kk --actor boss actor probe <worker>  # 同じ経路の既存コマンド
kk --actor operator prompt <ticket>
kk --actor operator --json prompt <ticket>
```

`probe` は boss 専用。worker CLI をプローブして登録簿のスナップショットを更新し、認証成功かつエラーなしなら Disabled の担当者を Active にする。結果は `actor probe` と同じ `{snapshot, is_authenticated, error}`。失敗時は有効化しない。プローブ結果を取得できれば失敗結果でも終了コード0となる既存仕様なので、`is_authenticated` と `error` を確認する。

`prompt` は Active な非 system Actor が利用できる。対象チケットの MewMew 相対 `instruction_ref` が指す非空の指示書、requires_info 先の最新レポート、生成した全6文脈を、既存サービスの共通アセンブラーで単一コードブロックにする。未提出レポートは既存経路どおり「成果物未提出」と表示し、参照済みファイルが欠落していればエラーにする。通常出力はコードブロックのみ。`--json` は `{ticket_id: {value}, instruction_ref, context_stamp: {generated_at, last_event_id, last_event_sequence}, text}` で、`text` が同じパッケージ本文。入力不足・読取失敗時は部分本文を出さず、通常は stderr、`--json` は `{code, kind, message, details}` を返して終了コード1。

両コマンドともチケットの状態を遷移させず、チケットイベントを追記しない。通常起動時の実行復旧・委任の失効記録も行わない。`prompt` は ContextFiles を再生成するが、提案作成・承認や生成プロンプト行の保存は行わない。JSON アダプターの `generate_prompt` は従来どおり承認済み proposal UUID を受け取り、その来歴と生成結果を保存する。

AGY アダプタのモデル切替は、`session/set_model` の応答を解析せず、成功後にセッションを読み戻して現在のモデルを照合する（AGY-MODEL-1）。

## Staging 領域（PERM-3）

spawn／resume の受理時点で、チケット専用の staging 領域 `MewMew/Staging/<ticket>/` を kk が用意し、ワーカーの許可範囲（許可根）に含める。ワーカーへは、環境変数 `KK_STAGING_DIR`、spawn プロンプトの節、resume 文脈 JSON の `staging_dir` の3経路で提示する。ワーカーの一時成果物・中間ファイルはこの領域に置く。許可判定は「道具が作用するパス」に対して行われ、staging 配下はその対象になる。

## 失敗した初期化の放棄

人間 boss は `kk --registry-db <installation-db> --actor <actual-boss> project abandon <run-or-project-id> --reason <text>` で未完了の初期化を放棄できる。完了済みプロジェクト・不明な ID・boss 以外の操作は拒否する。実行中のステップがある場合は終了を待って再試行する。

放棄は installation DB の events に実行者・理由・到達ステップ・元の plan と ID を記録し、同じトランザクションで初期化行と同じ ID の仮登録行・選択行を削除する。既存の提示・承認・ステップ履歴は保持する。checkout、project.db、他プロジェクトには変更を加えない。

同じパスで新しい plan を開始できる。checkout が既に存在する場合は `project init --plan <plan.json> --existing` を使う。放棄履歴に同じ LocalPath と Datastore がある場合は、途中で生成された project.db / project-plan.md があっても開始を許可する。各ステップの検証・承認は再度必要で、既存の project-plan.md と異なる Prompt の上書きは引き続き拒否する。plan JSON のキーは `local_path`、`remote_url`、`ticket_pattern` のように snake_case で指定する。

## 既存プロジェクトの取り込み（project init --existing）

既存 checkout を維持して初期化する場合は、plan JSON の LocalPath を既存ディレクトリにして次を実行する。新規作成の `project init --plan` は既存パスを引き続き拒否する。

```text
kk --registry-db <installation-db> --actor <actual-boss> --json project init --plan <plan.json> --existing
```

前提は LocalPath に `.git` がある Git repository で、origin が plan の RemoteUrl と一致すること。HTTPS・`git@host:path`・`ssh://` はスキームと認証情報、末尾 `.git`・`/` を除き、host の大文字小文字を無視して等価比較する。repository path の大文字小文字は区別する。RemoteUrl は既存の HTTPS remote またはローカル絶対パスの bare repository を指定し、Remote 段は存在検証だけを行う。remote の作成、clone、push は行わない。

未初期化の checkout だけを受け付ける。`<LocalPath>/<Datastore>/project.db` または `<LocalPath>/MewMew/project-plan.md` が既にある場合は開始を拒否する（上記の明示的に放棄した初期化の再実行を除く）。開始後の再開時にも既存 project-plan.md の内容が plan.Prompt と違えば上書きを拒否する。同じ内容なら保持する。origin と FrameworkUrl が等価な自己ホスティングは INIT-EXISTING の対象外。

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

#### 差し戻しに直した指示を付ける（PROMPT-2）

差し戻し（reject）の时候に、次の実行へ届ける直した指示を `--prompt` か `--prompt-file` で付けられる。両方を同時に指定、accept／fail への指定、空白だけ、読めないファイルはいずれも引数エラーで、判定も保存もされない。

```
kk verdict <ticket> --result reject --reason "<理由>" --reason-code <code> --reason-location <path> \
  --model <model> --session <session> --prompt "<直した指示文>"
```

指示は `verdict_prompts` に pending として保存され、そのチケットの次の `spawn` か `resume` で配送される。`resume` では文脈 JSON の `verdict_instruction`（verdict_id と原文）に入り、ワーカーの読む本文にも原文が含まれる。`spawn` では合成プロンプトの専用節として原文が含まれ、実行意図の記録に残る。配送が確定するのは実行が受理された時点なので、受理前に失敗した実行では指示は pending のまま残る。

明示プロンプトを渡した実行では保存済み指示はその実行で superseded になり、消費したセッション ID が記録される。新しい判定が記録された時点で、そのチケットの pending 指示は superseded になる。

`show <ticket>` の `verdict_prompts` が、指示の state（pending／delivered／superseded）と消費したセッション ID を示す。届け待ちの指示があるかどうかは DB を直接見ずにこれで確認する。

worker が正常終了して ticket が in_progress のままでも、その ticket に外部セッション本体の記録が一つ以上あれば、登録済みの非 system actor（operator 等）は `transition <ticket> --to interrupted --reason '中断理由'` で再開待ちにできる。セッションの状態は問わず、操作 actor と理由を従来どおり記録する。これは supervisor 管理の実行中にも同じ条件で適用され、プロセス停止が必要なら `interrupt` を使う。他の手動 transition は引き続き boss 専用で、cancel の boss 制限と accept の最終受理経路は変わらない。

表外の状態修復には boss の理由付き `force-grant --reason ...` が発行する一回限りの承認、または範囲の合う有効な委任を使う。`force <ticket> --to <state> --reason <reason> --auth <authorization-id>` は理由と承認者・実行者を記録する。

## Handoff と理解度確認

```text
kk <共通指定> handoff <ticket> --output <new-absolute-directory>
kk <新担当の共通指定> handoff-confirm <directory> --session <new-session> --summary '<目的・原則・再開点の実際の要約>'
kk <新担当の共通指定> handoff-status <directory> --session <new-session>
```

出力先は未存在にする。実在する指示書と参照アーカイブが必要。新担当は handoff.md、manifest.json、全6文脈、instruction.md、archive-reference.txt と参照先を読み、DB の実状態と照合する。生成イベントに対応する manifest hash と必要ファイルのハッシュは本体が検査する。

理解度確認の正本は events の `HandoffConfirmed`。パッケージ・Actor・新 session を結び、Memory に別記録を作らない（[MV6 §2.5](MeOwVERsE_MV6_Nyajesty機能定義.md)）。`confirmed` と `audit_ready` を確認し、`audit_events_without_confirmation` があれば調べる。同じ Actor の別 session の確認を流用しない。トップ判定の提出は CLI `verdict`、MCP `submit_top_verdict`、JSON アダプター `submit_verdict`、`ConsultService.SubmitTopVerdict` の直接呼び出しで `audit_ready` を必須とする。boss にも迂回指定はない。対象チケットの最新生成パッケージがない場合は `no_handoff`、提出 Actor・session に一致する確認がなければ `not_confirmed` として拒否する。生成時点の DB イベント連番以降に対象チケットの新しい報告・指示・判定・状態変更など、またはプロジェクト内の新しい手動操作があれば、確認済みでも `stale` として拒否する（handoff の生成・確認とアーカイブ生成だけでは古くならない）。拒否時には判定・イベント・状態変更を記録しない。`no_handoff` は生成→読了→確認、`not_confirmed` は最新パッケージの読了→確認、`stale` は再生成→読了→確認で解消する。API は要約の正しさを自動採点しない。CLI `review` は Stage1 の報告・検証確認であり、このトップ判定ゲートの対象ではない。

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

節目の提示方針は、boss への提示が必要な `ProjectStart`・`MilestoneStart`・`MilestoneEnd` と、記録のみの `TicketStart`・`TicketComplete`・`BeforeMerge`・`BeforeDelivery` に分かれる。後者は元のイベント自体が記録となり、受入やマージ承認などの既存ゲートは引き続き適用される。Doctor の `juncture-unpresented` は、前者が通過済みかつ `WizardPresented` 未記録の場合だけを指摘する。記録のみの節目は提示の有無にかかわらずこの指摘を出さない。全種類の節目の検出・一覧・任意の提示は従来どおり利用できる。

## 相談パネルの CLI トップ実行（スタイル3）

`/consultation` の「CLI トップに相談（スタイル3）」で、Active な非 system・`top-level` タグ付き Actor とチケットを指定する。
POST は既存の antiforgery 検証を通り、`INyajestyPanelApi.ExecuteAsync("consultation", fields)` の
`action=run_style3`、`actor`、`ticket` に到達する。指示書が必要で、`kk prompt <ticket>` と同じ
`InstructionProposalService.GeneratePromptAsync(actor, ticket)` が requires_info 成果物と全6文脈を組み立て、パッケージ全文を UTF-8 stdin に渡す。

コマンドは他の Host 設定と同じ `WebApplicationBuilder.Configuration` に置く。
`Style3Top:Executable`、配列 `Style3Top:Arguments`、`Style3Top:TimeoutSeconds`（既定120秒）、
`Style3Top:MaxOutputBytes`（既定1,048,576バイト、stdout と stderr の合計）を起動時に読み、固定する。
Host の content root は実行ファイルのディレクトリなので、appsettings.json を使う場合はそこに配置する。
環境変数や起動引数でも設定できる。operator が用意した相談用ラッパーの例:

```sh
export Style3Top__Executable=/absolute/path/to/consultant-wrapper
export Style3Top__Arguments__0=--consult
export Style3Top__TimeoutSeconds=120
export Style3Top__MaxOutputBytes=1048576
```

起動引数の例は `--Style3Top:Executable=/absolute/path/to/consultant-wrapper --Style3Top:Arguments:0=--consult`。
Executable は実行ファイルであり、シェルのコマンド文字列ではない。固定引数は `ProcessStartInfo.ArgumentList` で渡し、シェル展開を行わない。
パネル要求から executable・引数・制限値を変更できない。設定変更には Host の再起動が必要。

CLI は終了コード0で非空の stdout を返す。通常のテキスト（判定や申し送りも含む）は1件のノートになる。
提案の場合は stdout 全体を `{"kind":"proposal","body":"指示の草案"}`、
明示的なノートは `{"kind":"note","body":"申し送り"}` とする。`{` で始まる出力はこの JSON 形式として検証する。
空本文、不正 JSON、その他の kind は拒否する。stderr は上限内で捕捉するが相談本文には混ぜない。
提案はスタイル2と同じ `ConsultService.ProposeInstruction` で pending として保存し、boss の承認前に発行しない。
ノートも `ConsultService.AppendNote` と同じ内部記録処理を共有する。判定テキストから signed verdict の登録やチケット状態変更を実行しない。

来歴は、ノートでは既存 `source_ref` の `actor:...;ticket:...` に `;style3-host:{実行ファイルと固定引数のJSON}` を追加する。
提案には専用の来歴カラムがないため、既存 draft の先頭に `# Style-3 host run` とコマンドの JSON を付ける。
既存の提案一覧・MemoryItem 一覧に表示し、ノート一覧には source_ref も表示する。DB schema は変更しない。

未設定（`style3_unconfigured`）、起動失敗（`style3_launch_failed`）、非0終了（`style3_exit_failed`）、
時間切れ（`style3_timeout`）、出力超過（`style3_output_limit`）、不正応答（`style3_invalid_response`）では記録を作らない。
制限値不正は `style3_configuration`、入出力失敗は `style3_io_failed`。CLI の終了と両出力の読了が成功した後にだけ1件記録する。
時間切れ・出力超過・要求キャンセルでは実行中のプロセスツリーを停止し、パイプ処理を終了する。
パネル API の失敗は既存 `ErrorMapper` による ERROR-DTO を `PanelOperationException.ErrorJson` で運び、HTTP は400と
`{code, kind, message, details}` を返す。組み立て時の文脈再生成は失敗しても残り得るが、相談記録とチケット状態は変えない。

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


## アーカイブと文書の保全・復元

`report / review / verdict / accept` は状態・台帳・events のコミット成功後、自動で ZipDeKure を呼ぶ（AUTO-ARCHIVE）。他のコマンドは自動構築しない。出力の既存フィールドは保持し、`action_token`、`archive`、`archive_warning` を追加する。成功時は `archive` が既存形式の ArchiveRecord、`archive_warning` は null。保存失敗時も終了コードは0、操作の成功結果は保持し、`archive` は null、`archive_warning` は `{message, action_token, files}`（message は `Archive warning: action completed` で始まる）。JSON 以外の通常出力でも同じ警告フィールドが表示される。

| コマンド | action token | 収集ファイル（MewMew 内） |
|---|---|---|
| report | `report_<report UUID の N 形式>` | コピー済み `Reports/<ticket>/<生成 UUID>.md` と `Actions/<ticket>/<token>.json`（report・claims・検証結果・verified） |
| review | `review_<verdict UUID の N 形式>` | 対象の最新 report の body_ref と `Actions/<ticket>/<token>.json`（Stage1 の RecordedVerdict） |
| verdict | `verdict_<verdict UUID の N 形式>` | 最新 report の body_ref（存在時）と `Actions/<ticket>/<token>.json`（FinalAudit の RecordedVerdict） |
| accept | `accept_<verdict UUID の N 形式>` | 最新 report の body_ref（存在時）と `Actions/<ticket>/<token>.json`（受理の RecordedVerdict） |

manifest のファイル名は明示 `archive --files` と同じ workspace 相対パス。MewMew が既定の `.mewmew` なら `.mewmew/Reports/...` 等になる。レコード JSON は既存ドメインレコードをそのまま serialize した保存形式（CLI 出力の snake_case 形式とは異なる）。入力 claims ファイルの空白等は収集せず、report 内の確定 claims を保存する。claims の参照先、指示書、差分、任意の作業成果物は自動収集しない。別途必要なら明示 archive にファイルを指定する。

警告が出た場合は出力先の問題を解消し、`archive_warning.files` の各パスをそのまま `--files` に渡し、`archive_warning.action_token` を `--action` に使って下記の明示コマンドを実行する。確定操作そのものをやり直す必要はない。生成 JSON の書込み自体が失敗した場合は、`show <ticket>` に残る report/verifications または verdict から対象 UUID のレコードを JSON に保存して警告のパスへ配置してからリトライする（自動保存の失敗は DB の確定レコードに影響しない）。

同じ ticket と上記 UUID token の組合せには既存 archive を返す。重複 ZIP・sequence・ArchiveBuilt を作らず、既存ファイルも変更しない。既存 ZIP が欠落・破損している場合は `archive restore` の経路を使う。異なる UUID の判定は別のアクションとして保存する。従来の `--action report` や `--action accept` などの手動 action 名は引き続き実行ごとに新しい連番を作る。

ARCHIVE-REBUILD / A-DOCS の DB 単独回復対象は、保全済みアーカイブと採取済み参照文書である。worker と旧バイナリの書込みを止め、WAL を含めた整合世代を SQLite backup API 等で取得し、別の障害領域で保管して復元試験を行う。稼働中の project.db だけをコピーしてバックアップ完了とは扱わない。DB 内の hash は実ファイルのバックアップの代わりにならない。

```text
kk <共通指定> archive <ticket> --action accept --files <workspace相対ファイルまたはディレクトリ...>
kk <共通指定> archive preserve <archive-id>
kk <共通指定> archive restore <archive-id>
kk <共通指定> document capture Instructions/task.md
kk <共通指定> document versions Instructions/task.md
kk <共通指定> document restore Instructions/task.md --version 1 --out <未存在の出力先>
```

archive は明示構築で、アクション名は小文字 ASCII 英数字／underscore の1〜64文字。archive-id は ticket ID ではなく返却された UUID を使う。新規構築時は原 ZIP・manifest・entry bytes を DB に取り込む。旧 archive は preserve で実 ZIP を検証して保全し、欠落した旧 ZIP を参照だけから再作成しない。restore は DB の参照閉包・hash・size を照合し、再圧縮せず原 ZIP を記録済み zip_path に出す。一致する既存 ZIP は保持して ArchiveRestored を追記し、不一致の既存 ZIP は上書きせず失敗する。preserve の再実行は検証だけで新しい保全イベントを増やさない。

参照文書 ref は MewMew 相対パス。絶対パス・トラバーサル・symlink 経由の逸脱は拒否する。report 本文は登録 transaction で採取され、採取失敗なら登録も rollback する。CLI register / register-batch の指示書採取は登録後に行い、採取失敗は登録を維持して stderr に document-uncaptured を出す。後で配置した文書は document capture で採取する。同一 ref の最新版と内容が同じなら版を増やさず、変更時だけ次版を保存する。

document restore は版省略時に最新を使い、明示した出力先へ原バイトを書き出す。既存出力は内容一致でも上書きしない。workspace へ自動で書き戻さない。doctor の archive-legacy / archive-snapshot-invalid / archive-missing-recoverable、document-uncaptured / document-version-invalid / document-diverged / artifact-missing を読み分ける。未採取文書や作業ツリー全体の回復は保証範囲に含めない。

## ローカル信頼アンカーと Git projection（第1・2段）

```text
kk <共通指定> anchor init
kk <共通指定> anchor checkpoint
kk <共通指定> doctor
```

TRUST-ANCHOR の init は workspace の `.mewmew-anchor/config.json` と `anchors.jsonl` を新規作成し、既存設定・世代を上書きしない。Active な登録済み非 system actor を使う。boss の承認・受理を消費する操作ではない。checkpoint は SQLite の整合一時コピーから履歴を計算し、既存世代の全検証と確定 prefix／旧 key の照合後だけ追記する。元 DB の移行・イベント追記・文脈生成はしない。

診断は anchor-unconfigured（未導入）、anchor-uncovered（未発行・追加未確定）、anchor-invalid（形式・部分行等）、anchor-prefix-mismatch（確定履歴の不一致）、anchor-rollback（確定済み件数／key や世代の不足）を区別する。不一致を init やファイル削除で消して新 baseline にしない。doctor は発行・修復をしない。アンカーは復旧資料ではなく、第1段単独では DB とアンカー両方の改変や同時巻戻しへの独立した耐性はない。第1段の対象表・固定列と保証範囲は [MV4](MeOwVERsE_MV4_データ設計.md) を参照する。

第2段（ANCHOR-GIT）では checkpoint のローカル世代追記・high-water 更新後に、同じ workspace の `MewMew/anchor-projection.json` を一時ファイル＋rename で原子的に置換する。`--mew-mew` による別の文書配置とは独立した固定パスで、anchor と同じ workspace 解決を使う。ファイルは最新 head だけで、`projection_format`（`trust-anchor-projection-v1`）、世代の `domain`（`trust-anchor-generation-v1`）、`project_id`、`epoch`、`format`、`seq`、`anchor_digest` を含む。checkpoint 出力の `projection_path` と `projection_seq` は書込み成功を示す。書込みに失敗した場合はコマンドも失敗するが、追記済みローカル世代は巻き戻さない。

kk は Git コマンド・commit・notes 等を実行しない。projection は利用者の通常の承認付き commit に含める。**コミット済み projection が Git 履歴に残っている限り、ローカルアンカーの巻戻し・消失を検出できる**。doctor は現在の作業ツリーの projection を読むため、履歴にしか残っていない projection は利用者が通常の承認付き Git 操作で比較先に配置する必要がある。コミット前の projection は独立した保全にはならず、DB／anchor と Git 履歴の両方を支配する攻撃者への保護はない。独立ストレージ・収集サービス・バックアップ／自動復元機能ではない。

Inspect／doctor は projection の seq がローカル head より先、同じ seq の digest／世代識別子が不一致、または有効なローカル chain を失った場合に `anchor-projection-mismatch`（error）を出す。根拠には projection とローカルの seq／digest を併記する。古い projection が対応する世代と一致すれば finding は増えない。projection 不在なら第1段と同じ動作。固定ファイル名自体を projection の宣言とみなし、壊れた JSON・不完全／未対応の形式・読取り失敗は `anchor-projection-invalid`（warning）にする。projection は既存の DB prefix 検証に代用せず、既存 finding と severity も維持する。

## 起動所有とクラッシュ後の明示復旧

SESSION-IDENTITY では外部会話の本体を全履歴で一意にし、同一 ticket・worker・CLI の resume は本体を変えず試行を増やす。show の session_id は試行 ID、external_session_pk は本体 ID、attempt_no は本体内の試行番号。終了した試行の ID を別 ticket の spawn に再利用しない。

SUPERVISOR-RECOVERY は単一ホスト・ローカル FS・同一 project DB の協調入口で、起動前 intent と canonical DB path に付く `.execution.lock` の排他を使う。lockfile の存在は生存証明ではなく、削除による解除はしない。所有中は別 ticket でも supervisor_busy、不確定 intent や legacy 未終了試行が残れば recovery_required で新しい実行を止める。旧 writer・手動 worker・hardlink alias・複数ホスト・非ローカル FS は保証範囲外である。

```text
kk <共通指定> execution reconcile
kk <共通指定> execution show <intent-id>
kk <共通指定> execution resolve <intent-id> --version <現在版> --kind <種別> --reason '<理由>' --evidence '<根拠参照または観測>' --execution-absent
kk <共通指定> execution resolve-legacy <attempt-id> --kind <種別> --reason '<理由>' --evidence '<根拠参照または観測>' --execution-absent
```

まず operator が正確な worker・子孫・実行要求の不在を調べる。execution-absent はその確認の表明であり、CLI が OS の不在を自動保証するフラグではない。生存不明なら解決を実行しない。通常 CLI は登録済み非 system actor を要求する。reconcile はロック取得後、旧 owner 消失を確認できる reserved を abandoned、その他の未確定 phase を uncertain にし、legacy_unowned を記録する。自動 kill / spawn / resume や TTL での解放はしない。

未受理 intent の解決種別は not_started（未起動の根拠）または stopped_before_accept（停止・隔離と不在の根拠）。受理済み／legacy は result_unknown または completed_with_evidence を使う。completed_with_evidence は、正確な要求／試行との結合を含む根拠と `--exit-code <値> --process-exit-observed-at <UTC時刻>` が必要。show の現在 version と uncertain 状態を再検証し、CAS 不一致は再確認する。

result_unknown は exit_code / error_kind を NULL、outcome を unknown とし、ticket を interrupted にする。ended_at は解決時刻であり、実プロセス終了時刻の推測値ではない。completed_with_evidence の正常終了は in_progress を維持し、非0終了は interrupted とする。正常終了の証拠だけで processed・監査 accept・boss 受理へ進めない。予約前後の失敗でも業務データ不変と execution 制御履歴の追記は両立する。CLI の再開文脈生成まで含め全 DB／ファイルが不変という意味ではない。

更新前には旧 writer と worker を止め整合バックアップを取る。新規書込み後の自動 downgrade や、クラッシュ後の worker 監視への自動再接続は提供しない。

### 手動セッションの intent 処分（MANUAL-DISP-1、スキーマ 27）

Manual クラスの actor で spawn すると、ワーカーは起動せず手動セッションの記録だけが作られる。その intent が `stopping` 状態で残った場合は、チケットを `force` で `in_progress` へ戻してから `execution resolve` で閉じる。受理できる種別は `result_unknown` のみ。non-manual な intent の `stopping` は従来どおり conflict になる。

スキーマ 27 の移行で、プロジェクト内のアクティブな intent を一意にする部分ユニーク索引は manual を対象外にした。手動セッションの intent が残っていても、他の spawn が索引競合で塞がれることはない。


### Ticket relation direction and editing

`register --blocked-by <ids>` means this ticket is blocked by the specified tickets.
`register --blocks <ids>` means this ticket blocks the specified tickets. Both options
can be used together; arrays use the CLI's JSON/comma syntax. Earlier CLI versions
interpreted `--blocks` as blocked-by; update those invocations to `--blocked-by`.
Stored relations remain `(dependent, blocker, blocks)`, and all blockers must be
accepted before the dependent can become ready.

Any registered non-system actor can edit planning relations:

```sh
kk --actor worker relation add KKT-0002 KKT-0001 --kind blocks
kk --actor worker relation remove KKT-0002 KKT-0001 --kind blocks
```

For `blocks`, the first ticket is blocked by the second. `requires-info` (also
`requires_info`) and `relates` retain their stored from/to direction. Both endpoints
receive an event for each edit. Duplicate adds, missing removes, unknown endpoints,
and blocks cycles fail without storing relation or event changes. Cycle errors name
the tickets in the cycle, including self-blocking.

`register-batch` retains its explicit `relations: [{"from": ..., "to": ..., "kind": ...}]`
format and stored direction; its ticket items do not mirror registration relation
options. It validates the resulting graph, including existing tickets, atomically.


## In-flight progress: calm, breeze, gout

Choose a project default with `kk project wind calm|breeze|gout --actor <actor>`;
`kk project wind --actor <actor>` shows it. The default is `calm` when unset.
The value is stored in the project's `meta.progress_wind` setting. Setting it
requires an active registered non-system actor, as with project switching;
it does not require boss authority. Reading uses the usual registered
non-system CLI actor requirement.

- **calm**（無風）: silent until completion; the worker prompt is unchanged.
- **breeze**（温風）: one line describing what is being built now, such as
  `[42%] Display()メソッド実装中`.
- **gout**（痛風）: also include problems encountered, impressions, and current state.

`kk spawn <ticket-id> --actor <actor> --progress-wind breeze` overrides the
project default for that execution only, without saving the override.
Workers classify their own ticket's size and follow this cadence:

| Ticket size | Report cadence |
| --- | --- |
| Small | Every 50% (or only at completion) |
| Medium | Every 25% |
| Large | Every 10% or 5% |

From the worker's working directory, report with:

```sh
kk progress <ticket-id> --actor <actor> --percent 42 --note "[42%] Display()メソッド実装中"
```

The ticket must be `InProgress`, percent must be an integer from 0 through 100,
and the required note must contain 1–500 characters (not just whitespace).
Report completion before leaving `InProgress`. An active registered non-system
actor may report; boss authority and ticket assignment are not required.
Snapshot format 2 exposes each ticket's newest report as
`latest_progress: {percent, note, at, by}`, or `null` when absent.

`kk snapshot --out <path>` exports format 2. All format-1 fields retain their
names, types and meaning (including `recent_events`, whose kind names remain
PascalCase). The additions are:

- Tickets and milestones have `timeline: [{sequence, at, kind, actor, summary}]`.
  Every matching recorded event is included, ordered by ascending event rowid
  (`sequence`), regardless of timestamp or the 50-entry `recent_events` window.
  `at` is UTC; `kind` is the persisted snake_case event name. Ticket membership
  uses the event's ticket ID; milestone membership uses `Guidance.MilestoneId`
  recorded in the payload, including assignment and wizard events. Events are
  never inferred from a ticket's current milestone.
- Ticket `instruction` is the full current MewMew document addressed by
  `tickets.instruction_ref`, the same reference read by `kk prompt`. Approved
  proposals update that reference to their issued document; pending drafts,
  superseded references and historical `artifact_versions` captures are not
  selected. No reference, or an unavailable/unsafe file, yields `null`.
  Text, whitespace and newlines are preserved using the same UTF-8/BOM-aware
  decoding as prompt. The sanity cap is 1,048,576 UTF-16 characters; only an
  actual cut sets `instruction_truncated: true` (otherwise `false`).

Timeline summaries are capped at 300 UTF-16 characters, without splitting
surrogate pairs. State/force transitions show `from -> to: reason` (including
cancellation reasons); progress shows `percent% note`; verdict/review events
resolve the recorded `VerdictId` against the read-only ledger to show the decision
and reason; milestone progress-note events show `Guidance.Body`. Other events
show one identifying scalar, preferring reason, note, title, name, body, result,
decision, detail, operation or document/event identifiers, with bounded nested
object traversal. Objects and arrays are never dumped. Secret-like field names
(case/separator insensitive: secret, password/passwd/pwd, passphrase, credential,
token, key, auth, bearer, cookie, connection string) and their entire subtrees are
omitted. Malformed/empty payloads fall back to the persisted event name.

The exporter opens SQLite read-only, uses a read transaction, and publishes by
temporary-file rename. It does not migrate v19 databases: unsupported progress
columns stay null, absent event history yields empty timelines, and historical
events that do exist are still included. The unchanged watermark short-circuit
and `--full` behavior are retained. An existing format-1 file with the same
watermark is left unchanged; use `--full` to force its upgrade. Editing only a
live instruction file also requires `--full` when no new event was recorded.

### Automatic snapshot outbox (CLI only)

Configure one destination file per project:

```sh
kk project outbox --actor operator                  # show path, or "not set"
kk project outbox ../viewer/project.json --actor boss
kk project outbox off --actor boss                  # remove setting
```

The `snapshot_outbox` project `meta` key stores the path without a schema
migration. Absolute paths are accepted; relative paths resolve against the
project workspace, not the invoking shell's directory. Setting stores an
absolute path and reading also normalizes it against the workspace. With an
installation registry, this command uses the root-resolved project's datastore,
like `project wind` and `project language`. Showing requires an active registered
non-system actor; setting and clearing require an active human boss through
the existing `RegistryService.RequireBoss` authorization. Setting the destination
writes an initial format-2 snapshot immediately at the end of the command,
without recording an event or requiring the watermark to advance. Setting the
same path again also attempts publication, restoring a deleted snapshot while
preserving an existing file when its watermark is unchanged. Showing and clearing
the setting do not request an initial export.

For CLI commands, the events watermark (`MAX(events.rowid)`, zero for an empty
log) is captured before dispatch, including before ordinary startup work.
After successful completion, an advanced watermark triggers the existing
format-2 `SnapshotExporter` at the configured destination. This includes
registration, transitions, progress, verdict and acceptance events. Commands
that append no events leave the file's content and modification time unchanged,
except for the initial publication requested by setting the destination;
argument binding failures happen before startup, record nothing and do not
export. Failed commands do not publish. `snapshot` itself is excluded and
writes only to its explicit `--out` destination. With no outbox configured,
the hook returns after the meta read and performs no watermark query or export.
Clearing stops publication and retains the last exported file.

Publication is read-only with respect to project state, records no events,
uses the exporter's existing atomic replacement, and preserves an existing file
when its watermark is unchanged. The destination's parent directory must already
exist and be writable. Existing exporter protection applies: choose a destination
outside the datastore's directory and the MewMew directory. If publication fails,
the original command output and exit status stand; one warning line on stderr
names the outbox path and failure. In `--json` mode stdout remains the normal
command payload. The next successful CLI command that advances the watermark
will retry publication; setting the destination again also retries it, while a
read-only command does not. A failed initial publication retains the setting.

A file watcher on the outbox file (or its parent directory to observe atomic
replacement) is the intended transport trigger for a progress viewer. Changes
made through the Nyajesty Host/panels do **not** trigger auto-export in this
implementation; a future Host hook can add that boundary. A later CLI export
includes those persisted changes along with its own events.

Progress is self-reported: the framework records and displays it, never verifies
or gates it. Percentages may decrease; there is no monotonicity or truthfulness
check, and progress reports do not change the ticket status.

## User-facing language detection

The framework derives a language from the boss's own writing, without asking for
locale or storing nationality. Only human actors with `is_boss=1` supply samples:
the wizard's project-plan prompt (retained as an authored snapshot in the project
DB), immutable instruction captures made by the boss, registered instruction
proposals actually drafted by the boss, and explicit free-text boss inputs
(verdict/manual-status/force reasons, force authorization notes, VCS approval reasons,
milestone notes, progress notes, delivery notes, wizard results/decisions, and
delegation grant reasons). Approving an agent's instruction proposal does not make its
draft boss-authored. Presentation/template bodies, reports, generated context,
agent/operator writing, identifiers, URLs, hashes and fenced/inline code are not
language samples. Uncaptured live files are not read: a later agent edit cannot
silently become a boss sample. Projects created before this mechanism can supply
boss-authored instructions/notes or use an override; unprovenanced plan files
are not automatically attributed to the boss.

Detection is deterministic: Unicode script ratios identify ja (kana, plus Han in
the same sample), ko, ru, zh (Han without kana), ar, hi, el and he. Latin text uses
small built-in stopword sets for en, fr, de, es, pt, it and nl, with diacritic
hints. There must be at least 40 scored letters, at least 3 stopword hits to use
Latin evidence, confidence of at least 0.60, and a winner/runner-up margin of at
least 0.20 of retained supported-script letters. Latin evidence is distributed
among languages in proportion to stopword hits plus half-point diacritic hints.
Unrecognized Latin prose lowers confidence rather than implying English.

Initialization records the boss's plan prompt, detects while generating the first
context, and forces detection again when the wizard finishes. Before subsequent
context regeneration a SHA-256 watermark of the ordered boss sample IDs and
contents determines whether to recompute. Agent events do not change that
watermark. An unchanged watermark preserves `detected_at`. Presentations and
worker spawning also refresh changed samples before using the value.

```sh
kk project language --actor operator                    # show provenance and confidence
kk project language --detect --actor operator           # force automatic recomputation
kk project language ja --actor operator                 # manual override
kk project language --clear-override --actor operator   # remove override and recompute
```

These commands use the root marker or `--project <id>` with the registry, or
an explicit `--db` (which takes precedence), like `project wind`. Any active registered non-system
actor may read, detect, set or clear the value. Code and options are mutually
exclusive; a manual code must be a recognized language/culture code (e.g. `ja`,
`en`, `pt-BR`). The override has source `override`, confidence 1, and is never
clobbered by automatic detection or `--detect`; clear it explicitly first.

The existing `meta` table stores `user_language` (`undetermined` when unknown),
`user_language_source` (`detected` or `override`), `user_language_confidence`,
`user_language_detected_at`, and `user_language_watermark`. `user_language_plan`
holds the boss-authored initialization prompt. No schema migration is required.
A never-detected value displays as `undetermined` with a null timestamp.

When determined, `ContextFiles/00_purpose.md` and recorded juncture presentation
bodies receive `User-facing language: <code> (detected from the user's own writing).`
(or `(set manually).`). Worker prompts append a section asking for report
summaries and progress notes in that language. When undetermined, these three
outputs have no added language content and retain their previous bytes for the
same underlying data and generation timestamp.

This is heuristic steering, not a guarantee of the writer's language. Script
families and shared Latin vocabulary can be ambiguous; insufficient evidence
remains undetermined. The framework performs no translation, language validation,
or acceptance gating.


## Mechanical memory rollup (MEMORY-ROLLUP)

Memory is managed through the MCP `append_note` tool and the human panel;
rollup is exposed on that same MCP consultation surface:

```json
{"name":"rollup_memory","arguments":{"actor":"auditor","max_age_days":30,"keep_count":100}}
{"name":"rollup_memory","arguments":{"actor":"auditor","ticket":"KKT-0001","max_age_days":30,"keep_count":100}}
{"name":"get_memory","arguments":{"actor":"auditor","item_id":"<source or summary ID>"}}
```

These tools require an active non-system actor with the `top-level` tag and an
actor ID matching the MCP connection. They do not require boss authority.
The service API `MemoryService.RollupMemory` accepts an active registered
non-system actor. There is no automatic rollup or new CLI command.

Omitting `ticket` selects project-common memory in the resolved project DB;
specifying it selects only that existing ticket's memory. Membership comes from
the original `MemoryAppended` event's ticket, not editable/free-form SourceRef.
Legacy rows with no append event belong to project-common memory. Scopes never
mix. The panel's append path writes project-common memory.

Defaults are named constants `DefaultMaxAgeDays=30`, `DefaultKeepCount=100`;
both operation parameters must be nonnegative integers. Only unsuperseded,
non-critical, non-summary candidates participate in either threshold. Age is
strictly older than `now - max_age_days` (exact equality is retained unless count
selects it). Count retains the newest `keep_count` candidates by creation time,
then ordinal ID ascending for ties; exactly that many creates no count overflow.
Age and count selection are ORed. Zero keep count selects all candidates; zero
age selects only items strictly before now unless count selects them.

One new summary is returned as `{"summary": <MemoryItem>}`, or `{"summary": null}`
when no candidates qualify. Running again without new eligible items is a no-op:
no new summary or event. Summary insertion, original SupersededBy updates and
one `MemoryAppended` event commit atomically; source bodies are never changed or
deleted. Existing context change notifications therefore see committed links.

The body begins `Mechanical extractive digest (not authored synthesis).` Each
subsequent line contains importance, kind, UTC created_at, original id,
source_ref and excerpt, sorted by importance descending, time ascending, ordinal
ID ascending. SourceRef and excerpt are JSON strings (null refs remain null);
newlines/control characters are escaped. Excerpts contain at most 200 Unicode
scalars plus an ellipsis when truncated. Summary importance is the maximum of
its sources, and SourceRef is `memory-rollup:project` or `memory-rollup:<ticket>`.
Critical items and existing summaries are never folded. Automatic hierarchy is
one source-to-summary level; no synthetic or recursive summary pass is provided.

`MemoryService.ListMemory` (including the panel) and ContextService's generated
`50_memory.md` already omit superseded originals and now expose these summary
items. Existing importance ordering and context's 50-item limit still apply.
Consult `pull_context`, prompt/handoff assembly and CLI `context` inherit this
behavior. `get_memory` reads the complete item even after supersession; use the
source IDs in the digest to drill down and SupersededBy to follow upward.
`IConsultStore.ListMemory` and the SQLite context source retain all raw rows for
internal access. There is no schema change and no LLM call.

## OpenAI-compatible API workers

Register an `Api` actor with `CliKind.OpenAiCompatible`. Its `ExecutablePath` is a
non-secret endpoint JSON file reference, absolute or relative to the project DB's
containing directory. Missing or invalid files fail closed with
`api_endpoint_invalid`. An adapter constructed without an actor binding retains
`api_adapter_not_supported` behaviour. Each actor receives its own bound adapter.

```json
{
  "baseUri": "http://127.0.0.1:8080/v1/",
  "authentication": "None",
  "credentialReference": null,
  "modelsPath": "models"
}
```

For authenticated services use `"authentication": "BearerApiKey"` and set
`"credentialReference": "MY_API_KEY"`; export the actual credential as the
`MY_API_KEY` environment variable in the host process. The reference is a variable
NAME, never a literal key. No existing vault resolver is available. Presence means
that variable is set; it does not validate the credential or inference rights.
Keys are resolved in memory for each operation and used only in Bearer headers.
Never put a key in actor registrations, endpoint files, prompts or model names.
Response bodies/headers and exception prose are omitted from failure evidence;
known credential values are redacted from returned text and stored messages.

`baseUri` must be HTTP(S), include any API prefix and end with `/`; user info,
query and fragment are forbidden. `modelsPath` defaults to `models`, must be a
relative path without query/fragment, backslash or dot traversal. Unknown JSON
properties and invalid authentication methods are rejected. `None` requires a
null credential reference. Bearer references must be environment variable names
matching `[A-Za-z_][A-Za-z0-9_]*`. Redirects are disabled by the default transport.

Probe sends `GET {baseUri}{modelsPath}`. Receiving an HTTP response establishes
reachability independently of discovery. Discovery requires a successful response
with nonempty `data[].id`; these are the only source of allowed models. Activation
requires successful discovery, reachability and credential presence (or explicit
`None`). Version is `unknown`; inference is never used as an authentication probe.

Spawn issues `kk-api-<Guid:N>` and durably creates the conversation before sending
`POST {baseUri}chat/completions` with `model` and text `messages`. SpawnRequest's
`InstructionReference` and `PromptReference` strings become the system and user
content respectively; they are passed verbatim as text, not read as local files.
The exact requested model is retained without substitution. Only a complete
`stop` assistant text response is committed and returned as standard output.
Tools, function calls, audio, multimodal and partial responses are rejected.

History lives in `<project DB directory>/api-conversations/<session ID>.json`.
Each write holds a persistent exclusive `.lock` file, writes a unique temporary
file, flushes it to disk and atomically renames it in the same directory. Create is
insert-only; save compares the expected revision under the lock and increments
it once. Lock contention and stale revisions are observable storage failures.
Lock files must not be deleted during use. Atomic rename prevents a process crash
from exposing a partial JSON snapshot; an orphan temporary file can be removed
when no worker is running. This uses no database migration. As with existing
file stores, parent-directory fsync and power-loss guarantees depend on the OS
and filesystem; ordinary process restart reads the last published snapshot.

Resume validates the recorded ID, actor, endpoint reference, endpoint configuration,
model and ordered history before mutation or HTTP. Missing history fails explicitly.
It sends the stored system/user/assistant history followed by the new user text.
A failed initial attempt retains system/user only; resume replaces that uncompleted
user turn. Successful later turns are saved together as user/assistant pairs by
CAS. Changing endpoint configuration cannot redirect an existing conversation.

Interrupt cancels the local in-flight HTTP operation and yields an interrupted
completion, without committing partial assistant output. Unknown/not-running IDs
fail explicitly. Provider-side cancellation and billing cessation are not guaranteed.
The requested sandbox is unsupported/advisory; completion standard error records
that isolation belongs to the host, following OpenCode's advisory treatment.
`WorkingDirectory` does not grant an API worker filesystem access.

HTTP failures, transport failures and timeouts use `IApiErrorClassifier`. Quota
continues through the supervisor's existing `on_hold` path. Default retries are
zero; the adapter constructor permits one retry only for classified network
failures (including HTTP 5xx), never auth/quota/model errors or caller cancellation.
Default request timeout is 100 seconds; embedding code can configure it through
the adapter constructor. No external API is contacted by the contract tests.
The request/response shape follows the [official Chat Completions reference](https://developers.openai.com/api/reference/typescript/resources/chat/subresources/completions/methods/create).


## Boundary message watch and pending gateway buffers

`AddCore` / `AddTicketing` composes one resident pure-C# `BoundaryDebugService`,
`GlobalMessageRelay`, `MessageWatchDoctorHook` (`IDoctorHook`) and
`ResponsibilityGatewayFactory` per service provider. Create local gateways with
that factory so they share the watcher and doctor counters. `AddGlobal` alone
also registers the watcher and Global relay. No network transport is provided.
The host reads these startup settings through its usual configuration sources
(JSON, command arguments, environment variables); direct C# compositions may
register `BoundaryDebugOptions` and `GatewayBufferOptions` before `AddCore`.

| Configuration key | Environment key | Named default | Value |
| --- | --- | --- | --- |
| `BoundaryDebug:MaxRecords` | `BoundaryDebug__MaxRecords` | `BoundaryDebugOptions.DefaultMaxRecords` | 4096 records |
| `BoundaryDebug:Retention` | `BoundaryDebug__Retention` | `BoundaryDebugOptions.DefaultRetention` | `01:00:00` (1 hour) |
| `GatewayBuffer:Capacity` | `GatewayBuffer__Capacity` | `GatewayBufferOptions.DefaultCapacity` | 1024 pending messages per gateway |
| `GatewayBuffer:Retention` | `GatewayBuffer__Retention` | `GatewayBufferOptions.DefaultRetention` | `00:05:00` (5 minutes from enqueue) |

All limits must be positive. TimeSpan settings use `hh:mm:ss`. Settings are
captured at startup/construction; restart the host to change them.

Only dispatched group-boundary messages are recorded, at gateway/Global relay
points. Group-local messages stay in their existing event history. Records
include UTC timestamp, sequence, relay/next hop, source/destination `(group, role)`,
direction, kind, envelope serial, original timestamp, correlation identity,
history count, payload byte size and SHA-256. No payload bytes, excerpts,
decoded fields or credentials are logged or retained. Logging uses category
`MeOwVERsE.Global.Application.BoundaryDebugService` at Information level; configure
host logging filters/providers to retain these records as needed.

`BoundaryDebugService.Read(since)` (also exposed by the doctor hook) returns a
snapshot ordered by timestamp then sequence. Writes, reads and state queries
expire records aged at least the retention period. Writes evict the oldest
insertion when the count cap is reached. Lifetime count/age eviction and
record-failure counters survive evictions. Logger/hash/record failures cannot
escape into delivery; a logger failure may leave the memory copy available and
still increments the failed-record counter.

Pending messages are keyed by next-hop `(group, role)` with a shared per-gateway
capacity. Receive, Flush and pending state queries remove entries aged at least
the retention period, measured from enqueue time, not envelope time. Capacity
rejects the arriving message; expiry removes only expired messages. Both count
and notify `IDoctorHook`. Call `Flush` when a destination becomes available;
remaining messages are delivered in serial order, with enqueue order breaking
ties. Expiry is synchronous and lazy at these lifecycle/use points; no timer or
background thread is introduced. An idle buffer is swept before it can deliver
again. Normal duplicate-local suppression and invalid-message dead letters
retain their existing semantics.

`DoctorService.Diagnose` includes Warning `Diagnostic` records with subject
`message-watch` when cumulative counters are nonzero:

- `gateway-buffer-drops`: evidence `capacity_drops=N; retention_drops=N`.
- `boundary-trace-drops`: evidence `count_evictions=N; age_evictions=N; dropped_records=N`.

Healthy counters produce no watch finding. Existing doctor panels consume the
same diagnostics. Findings remain visible for the provider lifetime, including
after the underlying store has emptied; counters reset on process restart.
OtherGroup transmission across processes/machines remains deferred under MV5
§6.3/§7 because no current deployment has a second machine.

## テストスイートのポート競合対策（TEST-FLAKE-1、2026-12-14）

`ApiWorkerTransportTests` のフィクスチャは、空きポートを `TcpListener` で探してから `HttpListener` をその番号で起動する。この2段階の間に並行テストプロセスが同じポートを掴むと `HttpListenerException: Address already in use` でフィクスチャ生成が落ちる（2026-12-14 の全スイート実行で Contract 502件中1件が実際に失敗し、単独再実行では 36/36 通過した）。対策として、フィクスチャはポートの取り直しとリスナ再生成を最大10回まで再試行する。同型の「ポートを探して子プロセスへ渡す」形は E2E の `NyajestyTests`／`Style3HostTests` にも残っており、そちらで実測の失敗が出たら同じ再試行方針で直す。
