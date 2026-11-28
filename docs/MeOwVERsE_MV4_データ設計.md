# MeOwVERsE データ設計書（MV4「ミャーミャー」成果物）

版: v1.0（2026-11-09）
進め方: DB から設計しない。まずドメインモデル（集約・エンティティ・値オブジェクト）を定義し、その永続化として DB スキーマとファイル形式を導く。完了条件: MV3 の要件が要求する情報の全てに置き場所があること（§5 の対応表）。

## 1. ドメインモデル

### 1.1 Ticketing コンテキスト
- **集約: Ticket**（集約ルート）
  - TicketId（値オブジェクト: プレフィックス＋連番。文字列として不変）
  - Title / Kind（値オブジェクト: 7種の列挙）/ InstructionRef（MewMew 内の指示書への参照）
  - Status（値オブジェクト: 11状態。遷移は遷移表でのみ許可。on_hold 時は PreviousStatus を保持）
  - AssigneeId（担当者への参照。集約外は ID 参照のみ）
  - Relations（値オブジェクトの集合: RelationKind ＋ 相手 TicketId）
  - Baseline（値オブジェクト: 作業開始時の git HEAD と dirty ファイルのハッシュ一覧。in_progress 開始時に確定）
  - RejectCount / LastRejectReasonCode（差し戻しの集計。同一理由の連続検出に使う）
  - 不変条件: 遷移表外の状態変更を集約自身が拒否する（force は集約の外の承認文脈を経てのみ、§1.6）。
- **エンティティ: Session**（Ticket に属する実行単位）
  - SessionId（adapter が確定捕捉した外部セッションID）、WorkerActorId、CliKind、Model、StartedAt / EndedAt、ExitCode、ErrorKind（分類済みエラー）、CaptureProvenance（どの経路で ID を捕捉したか）

### 1.2 Verification コンテキスト
- **値オブジェクト: Claim**（種類： Exists / LineCount / HashEquals / SetEquals / CommandRun、対象、期待値）
- **エンティティ: Report**（TicketId、Seq、自由文、Claims の集合、提出者、提出時刻）
- **値オブジェクト: VerificationResult**（Claim 毎の成否、実測値、検証者＝システム、検証時刻）

### 1.3 Judgment コンテキスト
- **エンティティ: Verdict**（追記専用の台帳エントリ）
  - TicketId、Stage（Stage1 / Final / BossAcceptance）、Decision（accept / reject / fail / reverse）、ReasonCode、Reason、JudgeActorId、Model、SessionRef、DecidedAt
  - ReversesVerdictId（覆しの場合の対象。任意だが覆し時は必須）
  - PrevHash / EntryHash（ハッシュチェーン。前エントリのハッシュを含む自エントリのハッシュ）
- 不変条件: Verdict は作成後に変更・削除できない。訂正は新しい Verdict（reversal）でのみ行う。

### 1.4 Registry コンテキスト
- **集約: Actor**（担当者）
  - ActorId、DisplayName、ActorKind（human / cli / api / manual / system）、CliKind（codex / opencode / muse / none）、ExecutablePath、ProbeMethod、AllowedModels（実測スナップショット＋取得日時）、SkillTags、CostTier、MaxConcurrency、State（active / disabled / excluded）
  - boss は ActorKind=human の単一 Actor に BossFlag を持つ形で表現し、権限チェックはこのフラグでのみ行う（名前やラベルの文字列一致で判定しない）

### 1.5 Archive（MewMew）コンテキスト
- アーカイブ構築部品の正式名は **ZipDeKure**（2026-11-09 ユーザー決定により正式部品名として採用）。役割分担: MewMew はデータの総称、ZipDeKure はアクション毎の成果物アーカイブを構築する部品。旧 TaskSystem 時代の手作業 zip の後継であり、構築・命名・配置は全てシステムが行う。
- **エンティティ: ArchiveEntry**（TicketId、Seq、ActionKind、ZipPath、ZipHash、ManifestRef、CreatedAt）
- **値オブジェクト: Manifest**（同梱ファイルの一覧と各 SHA-256、生成メタ情報）

### 1.6 承認と手動操作（Ticketing 横断）
- **エンティティ: ForceAuthorization**（boss の承認文脈）
  - Scope（対象操作・対象範囲の記述）、GrantedBy（boss の ActorId）、GrantedAt、ExpiresAt（常時承認の場合。都度承認は単発レコード）、Note（boss の言葉の要約）
- **エンティティ: ForceOperation**（force 実行の記録: TicketId、FromStatus、ToStatus、AuthorizationId、ExecutedBy、Reason、ExecutedAt）
- **エンティティ: ManualOperationNote**（boss 手動操作の伝播管理: OperationEventId、AcknowledgedBy（監査者／オペレータの ActorId）、AcknowledgedAt。未確認の一覧が常時引ける）

### 1.7 イベント（全コンテキスト共有の台帳）
- **エンティティ: Event**（追記専用）
  - EventId、OccurredAt、ActorId、TicketId（任意）、EventKind、Payload（JSON)、ManualFlag（boss 手動操作か）、ForceFlag
  - 状態遷移は全て Event として記録され、Ticket の現状態は Event の最新適用結果として保持する（現状態はキャッシュであり、正は Event 列）

### 1.8 記憶（Consultation コンテキスト）
- **エンティティ: MemoryItem**（重要度付き履歴: Importance（critical / high / normal / low)、Kind（decision / fact / summary / note)、Body、SourceRef、CreatedAt、SupersededBy（任意））
- 要約の階層化: 実装済み（MEMORY-ROLLUP）。MCP `rollup_memory` / MemoryService が、プロジェクト共通または単一チケット内の未置換・非 summary・非 critical 項目を機械的な抜粋ダイジェストにまとめる。既定では30日より古い項目、または対象候補の最新100件から外れた項目を選ぶ。summary 自体の自動再要約は行わない（現状は原文→要約の1段）。合成・解釈を行う LLM 要約ではない。
- 要約 Body は固定の mechanical ヘッダーと、重要度降順・作成時刻昇順・ID ordinal 順の各原文メタデータ／最大200 Unicode scalar の抜粋を持つ。原文 Body は保持し、SupersededBy で上位要約を指す。要約内の原文 ID を MCP `get_memory` に渡すと全文と置換先を取得できる。通常一覧と ContextFiles は未置換項目（要約を含む）を表示し、ContextFiles の上限50件は維持する。原文・リンク・要約の保存は既存スキーマ内で原子的に行う。

## 2. DB スキーマ（SQLite）
永続化の正本。型は SQLite の素直な型で表す。時刻は ISO 8601（UTC）文字列、ID はテキスト主キー。

| テーブル | 主な列 | 備考 |
|---|---|---|
| actors | actor_id PK, display_name, actor_kind, cli_kind, executable_path, probe_method, allowed_models_json, skill_tags_json, cost_tier, max_concurrency, state, is_boss, created_at, updated_at | is_boss は最大1行のみ true（部分ユニーク索引で担保） |
| tickets | ticket_id PK, title, kind, status, previous_status, assignee_actor_id FK, instruction_ref, baseline_json, reject_count, last_reject_reason_code, created_at, updated_at | status の現値キャッシュ。正は events |
| ticket_relations | from_ticket_id, to_ticket_id, relation_kind, PK(from,to,kind) | 登録時に循環検出（アプリ層） |
| sessions | session_id PK（内部ID）, external_session_id, ticket_id FK, worker_actor_id FK, cli_kind, model, started_at, ended_at, exit_code, error_kind, capture_provenance | external_session_id にユニーク索引 |
| events | event_id PK, occurred_at, actor_id（actors FK なし）, ticket_id FK（NULL可）, event_kind, payload_json, is_manual, is_force | 追記専用。UPDATE/DELETE はアプリ層で禁止し、doctor が件数と連続性を検査 |
| reports | report_id PK, ticket_id FK, seq, body_ref（MewMew パス）, claims_json, submitted_by FK, submitted_at | seq はチケット内で連番 |
| verifications | verification_id PK, report_id FK, claim_index, result, actual_value, verified_at | claim 毎に1行 |
| verdicts | verdict_id PK, ticket_id FK, stage, decision, reason_code, reason, judge_actor_id FK, model, session_ref, decided_at, reverses_verdict_id FK（NULL可）, prev_hash, entry_hash | 追記専用。entry_hash にユニーク索引。チェーン検証を doctor が行う |
| verdict_prompts | verdict_id PK FK verdicts, ticket_id FK, prompt, state, delivered_session_id（NULL可）, created_at, updated_at | reject 判定に付された受付指示。台帳本体には列を持たせない |
| archives | archive_id PK, ticket_id FK, seq, action_kind, zip_path, zip_hash, manifest_ref, created_at | |
| force_authorizations | authorization_id PK, kind（force / acceptance / delegation), scope_json（対象プロジェクト・開発マイルストン・操作種別）, granted_by FK, granted_at, expires_at（NULL可）, note, revoked_at（NULL可） | 承認文脈と包括委任（FR-T08 / FR-T11）を同じ仕組みで管理する。委任は対象マイルストンの完了でも終了する |
| force_operations | operation_id PK, ticket_id FK, from_status, to_status, authorization_id FK, executed_by FK, reason, executed_at | |
| manual_operation_notes | note_id PK, event_id FK, acknowledged_by FK（NULL可）, acknowledged_at（NULL可） | 未確認 = acknowledged_by が NULL |
| memory_items | item_id PK, importance, kind, body, source_ref, created_at, superseded_by FK（NULL可） | |
| dev_milestones | milestone_id PK, name, repo_ref, branch_name, state, created_at, closed_at | 開発マイルストン（MV とは別概念）。tickets に milestone_id 列を追加して所属を表す |
| vcs_links | link_id PK, ticket_id FK, host_kind（github/gitlab）, branch_name, base_branch, pr_url, pr_state, merged_at | チケットと PR/MR の紐付け（FR-G03） |
| prompt_templates | template_id PK, juncture_kind, version, body_ref（docs/雛形集への参照）, updated_at | 節目ウィザードとシステムプロンプトの雛形（FR-G06）。使用時は版を events に記録する |
| projects | project_id PK, name, local_path, remote_url, host_kind（github/gitlab）, branch_strategy_json, datastore_path, created_at | プロジェクト登録簿（FR-G08）。MeOwVERsE 本体側の DB に置く。プロジェクト側 DB（ミャーミャー）は datastore_path の先にプロジェクト毎に生成される |

プロジェクト側の配置（初期化ウィザード FR-G07 が作る形）:
```
<project-repo>/
  MeOwVERsE/            … 本体の submodule（版を固定して取り込む）
  MewMew/               … プロジェクトのデータ群（MV4 §3.1）
  <datastore>/          … ミャーミャー（プロジェクトの DB 実体）
  ContextFiles/         … 生成される文脈ファイル
```
MeOwVERsE 本体のインストール（マシン側）と、プロジェクト repo 内の submodule は別物として扱う: 本体はマシンに先に導入され、初期化ウィザードを実行する主体であり、submodule はプロジェクトが版を固定して参照する写しである。
| meta | key PK, value | スキーマ版数、プレフィックス等の単一行設定 |

## 3. ファイル形式（MewMew / ContextFiles / handoff）
### 3.1 MewMew レイアウト（プロジェクト側に置くデータ置き場）
```
MewMew/
  .staging/<ticket-id>/<seq>/        … 構築中の一時置き場（完成後に削除）
  Archive/<ticket-id>/<seq>_<action>_<yyyymmdd-hhmmss>.zip
  Reports/<ticket-id>/<seq>.md       … レポート自由文（DB の body_ref が指す）
  Instructions/<ticket-id>.md        … 指示書
```
- zip の中身: instruction/ report/ review/ diff/（changes.patch、changed_files.txt、files/ に変更後ファイルを相対パス維持で同梱） evidence/（検証結果、実行ログ末尾、CLI 情報） manifest.json
- manifest.json: 全同梱ファイルのパスと SHA-256、チケットID、seq、action、生成時刻、生成者（システム版数）。形式は System.Text.Json で読み書きする素直な JSON。

### 3.2 ContextFiles 構成（v1）
Nyajesty が DB と MewMew から再生成する。手編集は次回生成で上書きされる（FR-C03）。
```
ContextFiles/
  00_purpose.md        … 目的と原則（MV1 概要の要約。docs 正本への参照つき）
  10_status.md         … 全チケットの状態一覧（生成時刻つき）
  20_decisions.md      … 署名付き判定の要約列（新しい順）
  30_open_items.md     … 未完チケットと再開点、未確認の手動操作の明示
  40_next.md           … 次チケットと指示書への参照
  50_memory.md         … MemoryItem の重要度順の抜粋
```
- 各ファイル冒頭に生成時刻と生成元（DB の最終イベントID）を打刻し、鮮度を判定可能にする。

### 3.3 handoff パッケージ
- ContextFiles の一式＋対象チケットの指示書＋直近 MewMew アーカイブへの参照を1つのフォルダ（または zip）にまとめたもの。生成規則は FR-M03 に従う。

## 4. 保持とローテーション
- events / verdicts は無期限保持（台帳の性質上、削除しない）。容量見込みは年間でも数十 MB 級。
- .staging は構築完了と同時に削除。失敗時は証拠として残し、doctor が残骸を報告する。
- ログファイル（実行ログ全文）は MewMew の evidence に末尾を同梱し、全文はプロジェクト側の作業領域に委ねる（MeOwVERsE の正本に含めない）。

## 5. 情報の置き場所 対応表（MV3 要件との照合・抜粋）
| MV3 の情報 | 置き場所 |
|---|---|
| 状態遷移と理由（FR-T02） | events（全遷移）＋ tickets.status（現値キャッシュ） |
| ベースライン（FR-S03） | tickets.baseline_json |
| セッションID と捕捉経路（FR-S01） | sessions.external_session_id / capture_provenance |
| エラー分類（FR-S04） | sessions.error_kind |
| プローブ実測（FR-S05） | actors.allowed_models_json ＋取得日時 |
| claims と検証結果（FR-V01/V02） | reports.claims_json / verifications |
| 署名付き判定と覆し（FR-J01/J02） | verdicts（ハッシュチェーン、reverses_verdict_id） |
| 差し戻し理由と連続検出（FR-J03） | verdicts.reason_code ＋ tickets.reject_count / last_reject_reason_code |
| 担当者登録簿（FR-R01） | actors |
| アーカイブとハッシュ（FR-M01） | archives ＋ MewMew の zip / manifest |
| force の承認文脈と実行記録（FR-T08） | force_authorizations / force_operations |
| 手動操作と確認状態（FR-T09/T10） | events.is_manual ＋ manual_operation_notes |
| 重要度付き記憶（FR-C 系） | memory_items |
| プレフィックス等の設定（FR-T06） | meta |

置き場所のない情報: なし（本書作成時点）。

---
次工程: MV5 では本書のモデルを前提に、サービス層 API、トップレベル口、MCP、adapter 契約、メッセージカタログを設計する。

---

## 追記（2026-11-11、KKT-0203 監査者決定）: sessions の一意性

KKT-0203 の実装で、§2 の「external_session_id にユニーク索引」と「resume は記録済みセッションへの継続」という運用が、無条件の一意性では両立しないことが判明した。次のとおり確定する: sessions の各行は外部セッションそのものではなく、その**実行試行**を表す。external_session_id の一意性は**未終了行（ended_at IS NULL）に対してのみ**課す（部分ユニーク索引）。同一外部セッションへの resume は新しい行を作り、終了済みの履歴行は保持する。チケットについても未終了行は最大1つとする。この読み替えにより §2 の索引指定と FR-S02 の resume 運用が両立する。

---
## 追記（2026-11-15、ARCHIVE-REBUILD 案A採択）: アーカイブの DB 単独復元（A-core）

理由: §2 の archives の参照・ハッシュは失われた本文の代替にならない。原 ZIP と同じバイト列を復元するため、既存 archives 列を変更せず、schema_version 15 で次の内容台帳をプロジェクト DB に加える。

§1.5／§2 補足: ArchiveSnapshot は既存アーカイブの ID・採取時刻・連番を維持した不変スナップショットである。

| 表 | 保存内容・制約 |
|---|---|
| archive_blobs | hash（小文字 SHA-256、PK）、size（実バイト数）、data（BLOB）。本文・manifest 原文・完成 ZIP をストリームで保存。同一 hash の再登録は size と全バイトを照合し、不一致なら上書きせず失敗 |
| archive_entries | archive_id（archives FK）、path（ZIP entry 名）、ordinal（Ordinal パス順、0始まり）、blob_hash（archive_blobs FK）、size。PK は (archive_id,path)、(archive_id,ordinal) は一意。manifest 自身はこの集合に含めない |
| archive_snapshots | archive_id（PK／archives FK）、manifest_blob_hash／zip_blob_hash（archive_blobs FK）、format_version（manifest 形式版、現行は1）、recipe_version（採取時 manifest の generator 文字列）、content_set_hash |

content_set_hash v1 は本文 entry を path の StringComparer.Ordinal 順に並べ、各行の `UTF8(path) + NUL + ASCII(小文字SHA-256) + NUL + ASCII(sizeのInvariantCulture十進表現) + LF` を連結したバイト列の SHA-256（小文字、BOMなし）と定義する。空集合は空バイト列の SHA-256。path は NUL・改行を含む制御文字、絶対パス、トラバーサル等を許さない。manifest と ZIP 自体は集合に含めず、それぞれ独立した BLOB 参照で照合する。

参照先の存在・hash・size・パス集合・順序・manifest メタデータ・原文・ZIP 内の全内容を照合してから確定する。新規構築は従来の「同一 transaction 内で seq／時刻確定→staging→ZIP→配置→台帳・BLOB 取り込み→commit」を維持し、commit 前に参照閉包を検証する。予約 transaction／DB commit 後の初回配置方式への変更は今回採用しない。

§3.1 補足: 保全済み MewMew ZIP は DB から出力する従属ファイルである。`archive restore <archive-id>` は BLOB／entries／manifest／ZIP の検証後、原 ZIP を一時出力して記録済みの MewMew 相対 zip_path に no-overwrite rename する。再圧縮や manifest の再生成はしない。archive_id・seq・created・zip_hash を変更せず、実行 actor の ArchiveRestored イベントを追記する。正常 ZIP が既存なら何も変更せず成功、不一致 ZIP が既存なら上書き・隔離せず失敗し doctor の診断対象とする。復元イベントの追記に失敗した場合、ファイル配置と DB commit は単一の原子操作ではないため、配置済みの正常 ZIP が残る場合がある。再実行で検証・履歴記録できる。

`archive preserve <archive-id>` は既存の実 ZIP を zip_hash・manifest・全 entry で検証し、正常な旧 archive のみ同じ ID／seq で取り込む。初回のみ実行 actor の ArchivePreserved イベントを追加し、再実行は実 ZIP と DB snapshot の検証のみ。snapshot のない行は legacy 未保全であり、欠落 ZIP を推測で作らない。doctor は `archive-legacy`（未保全）、`archive-snapshot-invalid`（BLOB／構成不整合）、`archive-missing-recoverable`（DB 検証済みで ZIP 欠落）を区別して報告し、修復・移行・削除を行わない。

§4／§5 補足: 整合 DB バックアップ（SQLite backup API 等で WAL も含む整合世代を取得）をアーカイブの回復単位とし、独立した障害領域に保管して復元試験を行う。旧 ZIP を検証して取り込めない過去データは保全未完了として記録する。「置き場所のない情報: なし」は取り込み完了範囲についてのみ成立する。文書参照と取得版を結ぶ artifact_versions は A-docs 待ちであり本実装には含めない。アーカイブ未収録文書と MewMew 全体の再生成について、FR-M02 全面達成を宣言しない。

---
## 追記（2026-11-15、A-DOCS）: 参照文書の内容版保存

理由: 指示書・報告書の相対パスだけでは、ファイルの消失や採取後の変更から提出時の原文を回復できない。A-core の `archive_blobs` を共有し、schema_version 16（migration 0016）で次の表だけを追加する。文字コードの変換や改行の正規化をせず、採取時点の原バイトを保存する。

```sql
CREATE TABLE artifact_versions (
    ref TEXT NOT NULL,
    version INTEGER NOT NULL,
    blob_hash TEXT NOT NULL REFERENCES archive_blobs(hash),
    size INTEGER NOT NULL,
    captured_at TEXT NOT NULL,
    captured_by TEXT NOT NULL,
    source TEXT NOT NULL CHECK(source IN ('report','instruction','manual')),
    PRIMARY KEY(ref, version)
);
```

`ref` は MewMew 相対パスであり、絶対パス・トラバーサル・配下のシンボリックリンク経由の逸脱を許さない。内容 hash が同じでも ref ごとに独立した履歴を持つ。同一 ref の最新版と SHA-256 が同じなら既存版を返し、採取時刻・actor・source も変更しない。異なる場合だけ最大 version + 1 を追記する。過去版を変更しない。archive seq、report seq と文書 version は独立しており、例えば同一本文を複数回提出しても文書版は増えない。

採取点は次のとおり。

- `VerificationService.RegisterReport` は報告本文の内容版（source=`report`）、report 行、検証結果、イベントを共有 SQLite transaction に入れる。processed 遷移を伴う場合も同じ transaction に含める。欠落ファイルや BLOB hash 不一致で採取できない場合は、登録全体をロールバックする。CLI は提出ファイルをバイト単位で MewMew にコピーし、この配置済み本文を採取する。サービス直接呼び出し時の既定 root は workspace/MewMew、CLI は設定された MewMew root を明示する。
- CLI `register` / `register-batch` は登録完了後、各 instruction_ref の実ファイルを source=`instruction` で採取する。採取不能でも登録は維持し、標準エラーに `document-uncaptured: <ref>: <理由>` を明示する。未指定の instruction_ref は採取対象外。後日ファイルを置いた場合は手動採取する。
- `document capture <ref>` は source=`manual` の手動採取であり、同じ内容の再採取は冪等。実行 actor と時刻を記録し、新しい system actor は導入しない。

復元例（通常の `--db` / `--actor` / `--workspace` / `--mew-mew` 指定を併用できる）。

```text
document capture Instructions/task.md
document versions Instructions/task.md
document restore Instructions/task.md --out recovered-task.md
document restore Instructions/task.md --version 1 --out recovered-task-v1.md
```

`versions` は version、hash、size、captured_at、captured_by、source を返す。`restore` は指定版（省略時は最新）の BLOB の SHA-256・実サイズ・版台帳の size を検証した後、一時ファイルから no-overwrite rename で指定出力先へ原バイトを出力する。既存出力先には一致・不一致を問わず上書きしない。検証失敗や存在しない版では出力しない。workspace への自動書き戻しは行わず、`--out` の明示を必須とする。

doctor は instruction_ref / body_ref の和集合について、内容版なしを `document-uncaptured`、最新版の BLOB 欠落・size/hash 不整合を `document-version-invalid`、現ファイルと最新版の差異を `document-diverged`（Warning）として区別する。実ファイル欠落は従来の `artifact-missing` で検出する。旧 schema に artifact_versions がなくても読み取り専用で未採取と診断し、移行・採取・修復・ファイル書換えを行わない。

FR-M02 の DB 単独復元保証範囲は **採取済みアーカイブと参照文書（instruction_ref / body_ref）** とする。上記 A-core 追記の「artifact_versions は A-docs 待ち」は本追記により解消する。ContextFiles と未採取の作業ファイルは含めない。ContextFiles の鮮度・再生成は 0401 の生成スタンプと生成処理が別途担う。整合 DB バックアップを回復単位とする点は A-core と同じであり、未採取文書を参照だけから推測して復元しない。

### 追記（2026-11-15、SESSION-IDENTITY 案A 採択）

2026-11-11 の監査者決定（行＝実行試行、未終了のみ一意）を土台として、本体の同一性を追加する。schema_version **17**（migration **0017**）では `external_sessions` と `session_attempts` に分離する。履歴を捨てず、全履歴で一意な外部会話と、終了・再開を繰り返す実行を区別するためである。

- 本体: `external_session_pk`、raw `external_session_id`（全履歴 UNIQUE）、`ticket_id`、`owner_actor_id`、`cli_kind`、`external_created_at`（不明なら NULL）、`first_observed_at`、`recorded_at`、`binding_ref`（不明なら NULL）。ticket・owner・CLI は固定する。外部 ID の trim・大小変換や推測 namespace は行わない。
- 試行: `attempt_id`（既存 `session_id` をそのまま保存）、本体 FK、正整数 `attempt_no`（本体内 UNIQUE）、従来の実行属性全列、`operation`（spawn/resume/unknown）、`outcome`（succeeded/interrupted/failed/unknown）、`legacy_order`、`recorded_order`。ticket・worker・CLI と本体の一致を複合 FK で強制する。本体単位と ticket 単位に `ended_at IS NULL` の部分 UNIQUE を置く。
- 番号は即時書込トランザクション内の MAX+1 と UNIQUE で保護する。rollback で番号は消費しない。本体＋試行＋ticket 遷移＋event は同一トランザクションで保存する。

試行の終了は会話の終端を意味しない。同 ticket・owner・CLI の記録済み ID への明示 resume は終了後も許可し、本体不変で試行だけを追加する。新規 spawn が既存本体の ID を返した場合は、終了済みであっても拒否する。resume へ暗黙変換せず、後発の所有 Run だけを cleanup する。別 ticket／owner／CLI による取得・resume は拒否する。実在検証失敗・会話消失は DB 不変で失敗し、新規 spawn へ fallback しない。中断は試行 ID に対応する所有 Run に限定し、復旧できない Run を外部 ID だけで停止しない。

0017 は raw 外部 ID の完全一致だけで旧行をグループ化し、最初の旧 rowid の内部 ID を本体 PK、同じ行の started_at を first_observed_at とする。external_created_at は NULL、旧 operation/outcome は推測せず unknown。attempt_no は旧 rowid 順の 1 始まり、legacy_order と recorded_order は旧 rowid を保存する。時刻の逆転や壊れた provenance、非 UUID の旧 ID だけを理由に履歴を捨てない。ticket・owner・CLI 不一致、未終了重複、欠損参照などの同一性衝突は一覧をエラーで報告し、meta・DDL を含む移行全体を rollback する。自動統合・分割・改名・行削除はしない。修正判断後の再試行でも対応と番号は決定的である。

移行前後で全旧列と記録順、events／verdicts の全列・payload・判定チェーンのハッシュの完全一致を検証する。verdict・handoff の session_ref は別用途の参照であり、FK 化・書換え・推測リンク追加をしない。保守時には worker と旧バイナリの書込みを停止し、整合バックアップを取る。commit 後の復帰は新規書込み前のバックアップが基本であり、新しい試行が生じた後の自動 downgrade は提供しない。

読取専用 `sessions` view は旧列を JOIN で再現し、本体 ID・試行番号等を加える。CLI show・Board・IPC は既存 `session_id` と外部 ID の意味を維持し、本体 ID と attempt_no を追加する。順序は view の暗黙 rowid に頼らず `recorded_order` を使う。doctor の滞留検査は試行を参照し、親子不一致・番号重複も診断する。未終了記録をプロセス生存の証明とはしない。MCP の権限・ツールは増やさない。実 CLI の会話消失／不在 ID 検証（SI-16）、複数ホスト予約・再起動復旧は別途受入対象とする。


### 自動イベント主体の正式登録（SYSTEM-ACTOR / migration 0018）

`ActorKind=system` は migration の seed のみで登録する。`system:zipdekure` は
`display_name='ZipDeKure (system)'`, `state='active'`, `is_boss=0` とする。
0018 は actors の CHECK を既存のテーブル再構築方式で拡張し、既存全列を保持する。
同 ID・同 kind の seed は重複挿入せず、同 ID・異 kind は上書きせず移行全体をロールバックする。

通常の Registry API は system の登録・state 変更・probe 更新を拒否する。
削除 API は存在しない。system は boss、worker、チケット担当者、判定者、受理者、
委任の付与・取消・行使主体になれない。相談・手動操作確認・VCS 等の通常の資格判定でも除外する。
ZipDeKure の自動 `ArchiveBuilt` 追記は共有 ID `SystemActors.ZipDeKure` を使用して継続する。

KKT-0201 の方針どおり、`events.actor_id` に actors FK は追加しない。
履歴イベントは無効化・削除済み actor を参照しうるため、追記時の権限判定は各サービスが担う。
system の正式登録は自動主体の身元を明示するもので、履歴の参照制約や操作権限の付与ではない。
doctor は読み取り専用で必須 seed の存在・kind・boss フラグ・state を検査し、欠落・改変を報告する。

## TRUST-ANCHOR 第1段（2026-11-15）

採択範囲はローカルの追記型チェックポイントと doctor の照合までとする。DB 単独の改変・末尾削除・DB+ZIP の協調改変は、アンカーファイルが無事なら検出できる。DB とアンカーの両方を支配する攻撃者への耐性は主張しない。初回観測前・未確定区間の整合改変も保証しない。hash は復旧資料ではなく、この機能は DB や ZIP を復旧しない。

`anchor init --actor <登録済みactor>` は `<workspace>/.mewmew-anchor/config.json` と空の `anchors.jsonl` を新規作成する。通常のグローバル `--db`、`--workspace`、`--json` を利用できる。設定は DB 外に置き、`project_id`（生成 GUID）、`epoch=1`、`format=1`、`latest_seq=0` を持つ。既存設定・世代ファイルを上書きしない。checkpoint 後の `latest_seq` は世代末尾削除の検出用のローカル high-water mark である。再初期化や epoch 更新による自動 baseline 化は実装しない。実行 actor は active な登録済み非 system actor を要求するが、計算は機械処理で、boss 権限や受理・承認を消費しない。新しい system actor は作らない。

`anchor checkpoint --actor <登録済みactor>` は SQLite backup API で一つの整合コピーを一時ファイルへ取得し、以後の全計算をその読取専用コピーから行う。元 DB の migration、書込み、イベント生成、ContextFiles 生成を行わない。コピーは処理後に削除し、永続 backup としては保存しない。schema 18/19（SUPERVISOR-RECOVERY で 19 を追加）と対象表の固定列順を明示的に検証し、未知版・欠落表・追加列を無視しない。

対象は以下の履歴に限る。「snapshot 全状態」（tickets の状態、actors、reports、権限、VCS、session、全 meta 等の全業務表）は第1段では対象外である。ただし判定0件の ticket も ticket ID の集合に含める。

| 対象 | 順序・拘束する情報 |
|---|---|
| verdicts | rowid 順の全列 root、全体件数・ID 順、ticket 別件数・ID 順・末尾 VerdictId / EntryHash・全列 root |
| events | rowid 順の全列 root、件数、末尾 event_id。payload_json は原 TEXT のまま |
| archives | archive_id の BINARY 順、全8列、全 key と行 digest |
| archive_snapshots | archive_id の BINARY 順、全列、全 key と行 digest |
| archive_entries | archive_id の BINARY 順・ordinal 数値順、全列、(archive_id,path) key と行 digest |
| archive_blobs | hash の BINARY 順、全 hash key・size・実 bytes の SHA-256。未参照 BLOB も含む |
| artifact_versions | ref の BINARY 順・version 数値順、全列、(ref,version) key と行 digest。未参照 ref・旧版も含む |

符号化 F は null=`00`、文字列=`01 || uint64_be(UTF8 byte長) || UTF8`、整数=`02 || int64_be`、bytes=`03 || uint64_be(長さ) || bytes`、生リスト=`04 || uint64_be(要素数) || 各要素のF`。UTF-8 は厳密に検証し、不正 UTF-8、非整数、int64 範囲外、未対応型はエラー。NULL/空文字を区別し、日時・Unicode・TEXT JSON を正規化しない。SQLite TEXT を bytes として取得してから復号するため、不正文字を置換して成功させない。既存 verdict-v1 と content_set_hash は変更しない。

テーブル root は `SHA256(F(["trust-anchor-table-v1", table, columns, orderedRows]))`。BLOB の root 列は `[hash,size,actual_sha256]`（data の実測 hash に置換）、ticket 別 root の table は `verdicts`。rowid は順序の観測に使い、数値自体は拘束しない。key は固定 key 列リストの F の SHA-256、行 digest は固定全列リストの F の SHA-256 とする。

世代は JSON 1行で、末尾 LF 必須。digest 本体は以下の固定順リストの F の SHA-256（小文字 hex）であり、JSON のプロパティ順や空白に依存しない。

```
["trust-anchor-generation-v1", project_id, epoch, format, seq,
 prev_anchor_digest, created_at, schema_version,
 [[name, columns, count, root, [[key,digest],...], tail_id, tail_hash],...]]
```

対象配列の順は上表の順、続いて ticket ID の BINARY 順の `verdicts/ticket/<ID>`。seq は1から連番、最初の prev は空文字、created_at は UTC の O 形式。前世代 digest、project/epoch/format/schema、各世代 digest を全行で検証する。空行・不正 JSON・部分末尾を読み飛ばさない。

checkpoint は世代ファイルを排他で開き、全行検証、最新世代との prefix 照合、新規1行追記、`Flush(true)` の順で実施する。不一致は追記を拒否する。続いて設定の latest_seq を fsync 済み一時ファイルから置換する。追記成功後・設定更新前に停止した場合、完全な新世代を次回そのまま検証できる。部分行は `anchor-invalid` とし、自動切詰めや修復をしない。ローカル設定とファイルを同時に巻き戻す攻撃、親ディレクトリやディスクの全損に対する独立した最新性・耐久性は保証しない。

prefix 照合は、verdicts 全体と ticket 別・events の先頭 N 件の全列 root、ID 順、末尾を旧世代と比較する。発生時刻が古い event の追記も rowid では新しい suffix となる。他表は旧 key が全て存在し、その全列 digest が不変かを比較する。新 key の追加や新 ticket は許容し、未確定と表示する。可変の業務状態を旧 root と等置しない。

| doctor Code | Severity / 条件 |
|---|---|
| anchor-unconfigured | Warning：設定なし。未導入を正常と同一視せず、全プロジェクト未導入の現状で Error にしないという段階採択の判断 |
| anchor-invalid | Error：設定・世代形式・seq・prev・digest・部分行・対応 schema/列・snapshot 読取の異常 |
| anchor-prefix-mismatch | Error：確定 prefix / 旧 key・内容不一致。Evidence に対象、seq、期待/実件数・root・末尾・key/digest 集合 hash |
| anchor-rollback | Error：設定 latest_seq より短い世代ファイル、または DB に確定済み key/件数が不足。後者は prefix-mismatch も併記。履歴削除と古い DB の復元の原因判別はしない |
| anchor-uncovered | Warning：初期化済みで未発行、または prefix 正常で追加あり。追加行数と新 ticket ID 件数の合計を表示し、重複する ticket 別判定集計は加算しない |

doctor はアンカーを発行・修復せず、CLI とパネルが同じ診断を使う。既存の内部整合性検査を併記する。アンカーの検証用一時コピー以外に永続データを書き込まない。

第2段に残すのは独立保管 B3（保管主体・基盤は boss 判断）、常駐 collector、CAS receipt、Git 自動投影、全業務状態と復旧用整合 backup、独立した最新 seq/epoch 確認・保持/復旧方針・epoch 遷移である。第1段で独立保管済み・自動保全済み・復旧可能とは表示しない。復旧時の承認や受理、remote 操作は自動実行しない。

### 起動前 intent・実行所有と復旧（SUPERVISOR-RECOVERY / migration 0019）

2026-11-15 の監査者判断により研究案 R を採用する。単一ホスト・ローカル FS・同一 project DB の対応入口が協調する範囲の保証である。記録なしで再起動する窓を、未確定予約が残り停止する窓へ変える。複数ホストの安全性、外部作用の exactly-once、自動配送・daemon・監視再接続は保証しない。旧バイナリ、adapter 直接呼出、他ツールによる手動実行、新旧 writer 混在は対象外。更新前に旧 writer と worker の停止を確認し、整合バックアップを取得する。自動 downgrade は提供しない。

0019 は既存の本体・試行・events・署名を変更せず、`execution_intents` と追記専用 `execution_intent_events` を追加する。intent は project DB の canonical path、固定 workspace、ticket、worker、CLI、operation、request schema/JSON/hash（指示・prompt 参照を含む）、予約時 ticket 更新時刻、owner nonce/host/PID/OS 開始時刻、将来の `proposed_attempt_id` を持つ。boot・子 PID/開始時刻・process group は取得不能なら NULL。確定 `attempt_id` は UNIQUE FK で受理前 NULL。未確定の外部 ID を本体・試行へ捏造しない。観測した raw ID・capture 根拠・各観測時刻・completion/解決証拠を台帳へ保存する。

state は reserved / launching / accepted / stopping / uncertain / finished / abandoned。非終端 5 state に対する project 部分 UNIQUE で一枠を保ち、version と owner nonce の CAS で遷移する。events は旧/新 state・version・観測時刻・判断 actor・理由・根拠を追記し、UPDATE/DELETE を trigger で拒否する。`intent_id` を指定した共通サービスへの同一要求の再送は既存状態/試行を返し、再 launch しない。異なる request によるキー再利用は拒否する。

DB の symlink と親ディレクトリの alias を解決したパスに `.execution.lock` を付けたファイルを、`FileShare.None` の非継承 handle で admission 前から終了 DB 確定まで保持する。ファイルの存在を所有証明に使わず、解放時に unlink/再作成しない。後発は別 ticket でも baseline/adapter 前に `supervisor_busy` となる。管理者による DB/lockfile 差替、hardlink alias、非ローカル FS は保証外。`*.execution.lock` は実行制御用の予約名であり、baseline のファイル内容 hash 対象から除外する。show/doctor はこのロックを取得しない。interrupt は既存の所有者 IPC に依頼し、所有者が stopping を先に commit して正確な Run だけを停止する。

開始時は lock → 復旧 → BEGIN IMMEDIATE 内で admission 再検査/reserved → baseline 準備値を intent に保存 → launching CAS commit → adapter → ID 観測 commit → 受理 transaction の順。受理 transaction は actor・ticket 状態/更新時刻・未終了・workspace・既存本体 ID を再検査し、本体/試行/baseline/業務遷移/event/accepted をまとめて確定する。保存拒否後は後発の所有 Run だけを停止し、Completion を確認して abandoned にする。停止確認不能、adapter の失敗だけで launch 有無を証明できない場合、Completion 観測/保存失敗は uncertain として残す。この間の所有 handle は supervisor の shutdown/dispose まで保持し、shutdown 後も durable intent が新規実行を遮断する。commit 後の通知例外は、transaction が unwind してから台帳を再読込して判定する。

**監査者による契約改訂（研究 §8.5、boss は覆せる）**: 旧「実在確認失敗時に DB 全体が不変」を、「tickets/baseline/本体/試行/既存 events/actors/既存 meta の業務データは不変。ただし execution 制御台帳には予約・拒否・放棄・不確定の履歴が追記され得る」へ改訂する。起動前 durable 予約と全 DB 不変は両立しないためである。`InvalidResumeLeavesEntireDatabaseUnchanged` は `InvalidResumePreservesBusinessDataAndAppendsControlHistory` に改名し、両方を明示検証する。研究 §8.6 に従い spawn baseline は受理時に反映する。`FailedCaptureLeavesReadyWithoutSession` の失敗時 baseline は NULL のまま、準備値は intent に残る。先行 baseline commit を廃止した変更であり、旧テストの黙示的緩和ではない。`DuplicateAdmissionAndConcurrencyLimitAreSerialized` は、より早い project 所有拒否 `supervisor_busy` を検証する。

復旧は最初の起動要求または `execution reconcile` でロックを取得した後に行う。reserved は同一 host の PID/OS 開始時刻による旧 owner 消失が確認できる場合だけ abandoned にできる。その他の reserved、launching/accepted/stopping は uncertain とし、旧 phase を event に残す。legacy 未終了試行は intent を backfill せず、intent_id=NULL/attempt_id 付き `legacy_unowned` 観測を一度記録する。未終了 legacy または非終端 intent がある間は `recovery_required`。TTL による解放、自動 launch/resume/kill/成功確定、processed/accept への進行は行わない。

手動操作は次の CLI で行う（通常の `--db` / `--actor` / `--json` を利用）。

```text
execution reconcile
execution show <intent-id>
execution resolve <intent-id> --version <現在版> --kind <種別> --reason <理由> --evidence <根拠参照/観測> --execution-absent
execution resolve-legacy <attempt-id> --kind <種別> --reason <理由> --evidence <根拠参照/観測> --execution-absent
```

登録済み非 system actor、空でない理由と根拠、operator が正確な worker/子孫/実行要求の不在を調べた明示確認が必要である。`--execution-absent` は事実確認の表明であり、コマンドが OS の生存を自動検証するという意味ではない。生存不明のまま解放する force はない。project lock と transaction/CAS の下で uncertain・現 version・本体/試行結合・ticket 状態を再検査する。未受理は `not_started`（未起動の根拠）または `stopped_before_accept`（停止/隔離と不在の根拠）で abandoned、受理済み/legacy は `result_unknown` または `completed_with_evidence` で finished/試行終了とする。completed は `--exit-code` と `--process-exit-observed-at` が必要であり、正確な要求/試行との結合を根拠に含める。正常完了なら ticket は in_progress を保つ。

result_unknown は exit_code/error_kind=NULL、outcome=unknown。ended_at/resolved_at は解決確定時刻であり、実プロセスの終了時刻を表さない。理由コード `recovery_execution_absent_result_unknown` と actor/根拠を event に残し、`process_exit_observed_at` は未知なら NULL。完了証拠の実観測時刻は別列/証拠 JSON に保持する。解決後の再実行は新しい明示要求である。

doctor は pending / stale / recovery-required / unowned-attempt / intent-inconsistent / result-unknown を診断する。stale は reserved/launching 最終観測から 5 分超のみ Warning。常駐しないため研究案の heartbeat は導入しない。lookup/attach unsupported、liveness unknown と表示し、死亡推定・修復・migration を行わない。旧 schema では表存在分岐で従来の診断を続ける。trust anchor は既存の固定対象表と旧世代の署名を維持したまま schema 18/19 を受け入れる。実行制御台帳は従来 anchor の対象表に追加しない。

現ソースの Nyajesty Board/Consultation は worker dispatch を公開していないため、その権限を新設しない。CLI の spawn/resume と所有者 IPC の interrupt は共通 ExecutionSupervisor を通る。将来 Nyajesty に dispatch を公開する場合も同サービスを必須とする。MCP の dispatch 非公開も維持する。


## 追記（2026-11-15、DOCS-RECONCILE）: schema 0019 までの照合索引

理由: §2 は初版の論理モデルであり、個別チケットの追加表・制約と migration の到達点を一覧できなかった。`SqliteTicketingDatabase.Migrations` の配列順を 0001〜0019 として記す。独立した SQL ファイル名ではなく、meta の `migration:NNNN` に対応する番号である。通常の書込接続は不足版を順に適用し、meta 更新と外部キー検査を含め一括 commit／失敗時 rollback する。doctor と anchor の読取経路は migration を実行しない。

| 版 | 内容 | 根拠チケット |
|---|---|---|
| 0001 | tickets、ticket_relations、events、force_authorizations、force_operations | KKT-0105 |
| 0002 | actors、単一 human boss 制約、Gemini / Claude Code の excluded seed | KKT-0201 |
| 0003 | actors の CLI 種別に fake 追加、sessions、未終了外部 ID／ticket の部分 UNIQUE | KKT-0203 |
| 0004 | reports、verifications（ticket 内 seq／claim index の一意性） | KKT-0204 |
| 0005 | verdicts、署名要素・覆し参照・entry_hash 索引 | KKT-0205 |
| 0006 | archives（ticket 内 seq、zip_path の一意性） | KKT-0206 |
| 0007 | tickets.milestone_id と索引 | KKT-0207 |
| 0008 | verdicts の decision CHECK に fail 追加、既存列・順序・hash 保持 | KKT-0208 |
| 0009 | actors の CLI 種別に open_ai_compatible 追加 | KKT-0304 |
| 0010 | memory_items、instruction_proposals、generated_prompts | KKT-0403 |
| 0011 | manual_operation_notes、既存手動イベントの補完、手動イベント INSERT 時の note 生成 trigger | KKT-0405 |
| 0012 | vcs_links、vcs_authorizations（push / merge） | KKT-0501 |
| 0013 | dev_milestones、branch_strategy、prompt_templates、active_prompt_templates | KKT-0502 |
| 0014 | force_operations の authorization FK、旧操作に必要な legacy 承認行の補完 | KKT-0504 |
| 0015 | archive_blobs、archive_entries、archive_snapshots | ARCHIVE-REBUILD |
| 0016 | artifact_versions（archive_blobs を共有） | A-DOCS |
| 0017 | external_sessions、session_attempts、読取専用 sessions view、旧行の検証付き移行 | SESSION-IDENTITY |
| 0018 | actor_kind=system、system:zipdekure seed、衝突時 rollback | SYSTEM-ACTOR |
| 0019 | execution_intents、execution_intent_events、project の非終端枠・version CAS・追記専用 trigger | SUPERVISOR-RECOVERY |

`projects` / `project_initializations` / `project_selection` は KKT-0503 の installation registry（`SqliteProjectStore`）が別途作成する。上表に架空の migration を割り当てない。TRUST-ANCHOR と CONTEXT-GC に DB migration はない。

§1.1／§2 の sessions は 0017 以降、本体と試行への追記を正とし、旧 sessions 表への書込を案内しない。2026-11-11 の部分 UNIQUE は試行の未終了制約へ引き継がれ、raw 外部 ID は本体の全履歴で一意である。0017 追記の「実在検証失敗は DB 不変」は、後掲の SUPERVISOR-RECOVERY 契約改訂（業務データ不変、制御台帳には追記可能）を適用する。

§1.3 の Stage は実装では `stage1 / final_audit` の2値で、独立した BossAcceptance 値はない。boss の受理は FinalAudit / Accept の署名付き追記と手動フラグ付き状態遷移、委任時は委任 ID を伴う追記で識別する（KKT-0205 / KKT-0208 / KKT-0504、`BossAcceptanceService`）。§2 の verdicts には `reason_location` も保存する。§2 の prompt_templates は body_ref ではなく本文 body と (template_id,version) を保持し、active_prompt_templates が使用版を指す（KKT-0502）。§3.1 の CLI レポート本文は seq 名ではなく `Reports/<ticket>/<UUID>.md` にコピーし、body_ref で結ぶ。report seq は DB 上の提出順である（KKT-0208 / A-DOCS）。

ARCHIVE-REBUILD 追記の「正常 ZIP が既存なら何も変更せず成功」は、ZIP 内容・archive ID・seq・時刻・hash を変えないという意味に訂正する。`ZipDeKure.RestoreArchive` は既存 ZIP の一致時も `ArchiveRestored` イベントを追記する。`preserve` の再実行は新しい保全イベントを追加しない。

### ContextFiles の公開と世代保持（KKT-0401 / CONTEXT-GC）

§3.2 の6文脈は `.context-generations/<GUID N形式>/` に一括生成し、`ContextFiles` の相対 symlink を同一 FS 上の rename で切り替える。既存の通常ディレクトリを上書きしない。公開と読取、明示 GC は `.context-generations/.lock` の排他を共有する。世代ごとの生成スタンプには最終イベント ID と連番も含める。

§4 の保持規則に明示 GC を補足する。`context gc [--keep 5] [--min-age-hours 24] [--dry-run]` は current の参照先、最新 keep 世代、最終更新から min-age-hours 未満を保護する。keep は1以上、時間は有限の0以上（0で時間保護なし）。生成順はディレクトリ作成 UTC、同時刻は名前の ordinal 降順。更新時刻はディレクトリと内部ファイルの最大値で判定する。読み手不在を証明する仕組みではないため、長い読取には猶予を調整する。

領域全体を検査し、未知項目・symlink・内部サブディレクトリがあれば削除前に停止する。削除対象を `.gc-trash-<id>-<ticks>` へ rename して削除し、残った trash は次回の明示 GC で回収する。dry-run は trash も削除せずイベントも追記しない。実行成功時は ticket_id=NULL の `ContextGenerationsPruned` を actor・時刻・保持／削除／trash 一覧とともに記録する。ファイル削除と DB 追記は単一 transaction ではなく、削除後の停止や DB エラーで完了イベントが欠け得る。doctor は `context-gc-trash-leftover` を報告するだけで削除しない。操作例は [運用手順](operations.md#contextfiles-世代の明示-gc) を参照する。

## 追記: REGISTRY-SELECT の対象解決

schema v21（0021、REGISTRY-SELECT）は `meta.selection_model=root-identity-v21` を記録する。対象は明示 DB → root marker `.meowverse/project.json` → `--project <id>` と登録簿の順で解決し、`project_selection` は legacy・情報用として残る。

## 追記: PROMPT-2 の verdict 受付指示

schema v26（0026、PROMPT-2）は `verdict_prompts` を新設する。既存の表は一切変更しない。verdicts 台帳は追記専用のハッシュチェーンであり、本テーブルへ列を足したり既存行を更新したりしない。

| verdict_prompts | verdict_id PK FK verdicts, ticket_id FK tickets, prompt, state（pending／delivered／superseded）, delivered_session_id（NULL可）, created_at, updated_at |
|---|---|

state は `pending`／`delivered`／`superseded` の3値。`delivered_session_id` はその指示を消費した試行のセッション ID で、未消費は NULL。ticket_id と state の索引を持つ。

指示は reject 判定に付されたときだけ保存され（`kk verdict --result reject --prompt|--prompt-file`）、次の実行（spawn または resume）で配送される。配送は実行が受理された時点で確定し、受理前に失敗した実行では pending のまま残る。保存済み指示より明示プロンプトが優先され、その場合保存済み指示は superseded として消費記録が残る。新しい判定が記録された時点で、そのチケットの pending 指示は superseded になる（session は記録しない）。
