# MeOwVERsE プロトコル設計書（MV5 成果物）

版: v1.1（2026-11-20、ERROR-DTO: CLI JSON エラー形式の破壊的変更と統一 DTO の実装）
完了条件: 実装者が本書だけを見て fake adapter と実 adapter を同じ契約で書けること。「調査時点で分かった事実」と「実行時プローブで確定させる事項」を分離して記す。

## 1. 全体原則
- コアは JSON を返すサービス層であり、CLI（kk）/ MCP / Nyajesty はその薄い皮（FR-C01）。
- 全ての操作は実行者（ActorId）を伴う。実行者を伴わない呼び出しは受け付けない（NFR-05）。
- エラーは構造化して返す: `{ code, kind, message, details }`。kind は adapter エラー分類（§4.4）と共通の語彙を使う。
- プロトコルの変更は追加のみ（既存の項目名・意味を変えない）。破壊的変更は版数を上げ、移行手順を伴う。

### 1.1 統一エラー DTO（ERROR-DTO、実装済み）

`KittenKitten.Common.Domain.AdapterError` を CLI / MCP / worker adapter 共通の唯一の DTO とする。
既存 adapter 契約を再利用し、JSON は常に `{code, kind, message, details}` の4項目。
`kind` は §4.4 の7分類を維持する。`details` は既存の構造化文脈または証拠文字列を保持し、文脈がなければ `null`。
`ErrorMapper.FromException` が全口共通の決定的な変換を行う。

| 例外／入力 | code | kind | message / details |
|---|---|---|---|
| `FrameworkErrorException`（既存 adapter エラーの伝達） | 元の code | 元の kind | 元の DTO をそのまま保持 |
| `UnauthorizedAccessException` | `auth_required` | `auth` | 元のメッセージ / null |
| `ArgumentException`（派生型含む）、`ValidationException`、`InvalidDataException`、`JsonException`、`FormatException`、`OverflowException` | `cli_failed` | `unknown` | 元のメッセージ / null |
| `KeyNotFoundException`、`FileNotFoundException`、`DirectoryNotFoundException` | `cli_failed` | `unknown` | 元のメッセージ / null |
| `InvalidOperationException`（`HandoffNotReadyException` 含む） | `invalid_status` | `unknown` | 元のドメインメッセージ / null |
| その他（キャンセル・I/O・DB 等）、予期しない内部例外を包む例外 | `cli_failed` | `unknown` | `An unexpected error occurred.` / null |

既存 `auth_required` / `invalid_status` と adapter の `cli_failed` / `api_failed` 等の code を再利用する。
汎用の validation / not-found / unexpected に対応する専用 code は既存語彙にないため、
これらは既存の汎用 CLI／プロトコル失敗 `cli_failed` / `unknown` に揃える。
この legacy code は MCP でも同じ意味で使用する。カテゴリを区別する新しい code や kind は追加しない。
予期しない内部例外を包む場合は、外側のメッセージにも内部情報が含まれ得るため固定文へ置き換える。

CLI の失敗時 `--json` 出力は DTO 自体（外側の `error` キーなし）。通常出力のエラーは stderr、終了コードは従来どおり。
予期しないエラーの内部情報は通常出力でも公開しない。
MCP のツール失敗は既存の `McpException` 経路に DTO の JSON を渡し、`isError: true` の text content として返す。
ツール引数の必須項目・型・UUID 検査も DTO を返す。未知のツール名など JSON-RPC のプロトコルエラーは従来の扱いを維持する。
CLI と MCP は同一の例外に同一の code / kind を返す。handoff gate の拒否文言は保持する。
移行手順は [operations.md](operations.md) の CLI JSON エラー形式を参照。

## 2. サービス層 API（操作カタログ）
操作はドメイン毎に grouped する。各操作は「入力 → 出力」の JSON 契約を持つ（型の詳細は MV7 の機能定義でコマンド単位に確定する）。

| 群 | 操作 | 書/読 | 備考 |
|---|---|---|---|
| Ticket | register（単発）, register_batch（一括）, get, list, list_events, transition, force_transition | 書/読 | force_transition は承認文脈IDが必須（FR-T08）。list_events は MV6 からの差し戻しで追加 |
| Actor | list, get, update_probe | 読/書 | probe の実行と結果の登録 |
| Session | spawn, resume, interrupt | 書 | adapter 契約（§4）を通じて実行 |
| Report | submit, get, verify | 書/読 | verify は検証の実行と結果取得 |
| Verdict | submit_verdict, list_verdicts, reverse | 書/読 | 署名要素が必須（FR-J01） |
| Archive | build（ZipDeKure）, list, get_manifest | 書/読 | |
| Context | regenerate_context, get_context, generate_handoff | 書/読 | |
| Consult | pull_context, propose_instruction, list_proposals, submit_top_verdict, append_note | 書/読 | トップレベル口（§3）の実体。list_proposals は MV6 からの差し戻しで追加 |
| Doctor | diagnose, list_stalled, list_unacknowledged_manual_ops, acknowledge_manual_op | 読/書 | 手動操作の確認は acknowledge で行う（FR-T10） |
| Memory | append_memory, list_memory | 書/読 | 重要度付き |

## 3. トップレベル口（4操作の仕様）
トップレベル（監査者）は worker に直接触らない（FR-C02）。口は次の4操作のみ:

| 操作 | 意味 | 入力の要点 | 出力の要点 |
|---|---|---|---|
| pull_context | 文脈の取得 | 対象チケットID（任意） | ContextFiles の内容＋生成スタンプ（生成時刻・最終イベントID)、未確認の手動操作の有無 |
| propose_instruction | 指示の提案 | 指示書ドラフト、対象チケット | 提案置き場への登録結果。正式な指示書になるのは登録・承認の手続きを経てから |
| submit_verdict | 最終監査の判定提出 | チケットID、判定、理由、監査者のモデルとセッション参照 | 署名付き Verdict の登録結果（verdict_id） |
| append_note | 文脈への申し送り | 本文、重要度 | MemoryItem の登録結果 |

スタイル別の実現:
- スタイル2（現在前提・Muse）: Muse は Nyajesty／サービス層へ直接アクセスし、上記4操作を用いる。
- スタイル1（ChatGPT）: 同じ4操作を MCP ツールとして公開する（§5）。意味は同一。
- スタイル3（CLI トップ）: Nyajesty が CLI セッションへ ContextFiles を渡し、CLI の出力（判定・指示）を同じ4操作で取り込む。

## 4. worker adapter 契約
### 4.1 インターフェイス（Domain 層に置く抽象）
adapter は AgentDispatch コンテキストの Infrastructure が実装し、Domain 層の次の抽象に従う:
- `ProbeAsync()` → ProbeResult（バージョン、認証状態、利用可能モデル一覧、取得時刻）
- `SpawnAsync(SpawnRequest)` → SpawnResult（確定捕捉した外部セッションID、開始時刻）。**ID を確定できない場合は例外ではなく失敗結果を返し、チケットは in_progress に入らない**
- `ResumeAsync(ResumeRequest)` → 記録済みセッションIDへの継続のみ。ID の実在検証に失敗したら DB を一切変更せず失敗を返す
- `InterruptAsync(sessionRef)` → 中断の要求と結果
- 共通: SpawnRequest はチケットID、指示書参照、作業ディレクトリ、サンドボックス指定、モデル指定を含む。モデルの勝手な変更は禁止（不在時は model_unavailable で失敗）

### 4.2 CLI 別の確定事実（2026-11-09 調査＋2026-11-10 KKT-0102 実地確認で確定）
| CLI | セッションIDの捕捉経路（確定事実） | 継続 | 実測メモ |
|---|---|---|---|
| Codex | `codex exec --json` の `thread.started` イベントの `thread_id` が唯一の経路（実地で捕捉成功） | `codex exec resume <SESSION_ID>`（`--last` は使用禁止）。同一 thread_id の再発行と応答完了まで実地確認済み | 版 0.167.0（npm `@openai/codex`、Mac 実測）。login は ChatGPT 連携で有効。**起動時は stdin を閉じること**（開いていると追加 input 読み取りでブロックする）。信頼外ディレクトリでは resume 側にも `--skip-git-repo-check` が要る。モデルは spawn 毎に明示するか、config の既定が有効なモデルであること（無効な既定モデルだと resume が失敗する。実例: 既定 `gpt-5.4-mini` は ChatGPT 連携では未対応だった） |
| OpenCode | `opencode run --format json` のイベント流に含まれる `sessionID`（初回イベントから出現。実地で捕捉成功） | `-s/--session <id>` の明示のみ（`-c/--continue` は使用禁止）。同一 sessionID の継続を実地確認済み | 版 1.19.5（npm `opencode-ai`、Mac 実測）。認証は Anthropic（oauth）/ OpenCode Go（api）/ Zhipu（api）の登録あり。**無料枠モデルの利用には 1.18.0 以上が必要**（1.17.13 では HTTP 426 UpgradeRequired） |
| Muse | `--session-id <uuid>` をこちらから指定して起動する方式が可能 | 同じ `--session-id` で継続 | 導入可否と課金は KKT-0303 で判断（未実施） |
| API（ローカルLLM等） | セッションの概念は adapter 内部で発行する内部IDで代替 | 内部IDによる会話継続 | エンドポイント到達性、モデル名（未実施） |

### 4.3 プローブ結果の形式
ProbeResult は JSON で表し、そのまま actors のスナップショットへ保存する: `{ cliKind, version, authStatus, models[], probedAt, rawSummary }`。

### 4.4 エラー分類（全 adapter 共通の語彙）
| kind | 意味 | システムの振る舞い |
|---|---|---|
| auth | 認証切れ・未ログイン | 自動リトライしない。担当者を要確認として提示 |
| quota | 上限到達 | チケットを理由=quota で on_hold にする |
| context | 文脈超過 | handoff／分割の検討対象として提示 |
| model_unavailable | 指定モデルが使えない | 勝手に別モデルへ切り替えない。失敗として記録 |
| network | 通信障害 | 1回の再試行まで可（回数は設定値） |
| sandbox | 実行環境の制限 | 失敗として記録し、サンドボックス指定の見直しを提示 |
| unknown | 上記以外 | 出力の末尾を証拠として保存し unknown で記録 |

分類パターン（CLI の出力文字列との対応表）はバージョン管理される定義ファイルに置き、コードに直書きしない。

## 5. MCP ツール定義（スタイル1 用）
- ツールはサービス層 API の部分集合を公開する。読み取り系（get / list / pull_context）と書き込み系（register / transition / submit_verdict 等）を明確に分け、書き込み系は呼び出し側の Actor を必須とする。
- 最終受理（boss 権限）のツールは公開しない。MCP 経由では受理できない（FR-J04 の担保）。
- ツール名はサービス層の操作名と一致させる（皮が違っても語彙は1つ、UL の原則）。

## 6. メッセージカタログ（境界メッセージの契約）
メッセージは「過去形の事実」。本カタログに載るのは**境界メッセージ**（ドメイン間・グループ間を跨ぐアプリケーション挙動のメッセージ）と**基盤メッセージ**だけである。責任内のローカルな PubSub やテンポラリなメッセージは実装の詳細であり、カタログの対象外（素の型付き PubSub を使う）。

境界メッセージは**発行時点で**エンベロープ＋ペイロードの統一形式（§6.1〜§6.2）で発行される。「途中で包む」ことはしない。ペイロードの型はレコードとして Domain 層（共有カーネル側の契約置き場）に定義し、変更は追加のみ。購読者は最終的な宛先であり、実際の配送は §6.1 の経路（責任内 Core とグループ Core の中継）を通る。

| メッセージ | 分類 | 発行者 | 主な購読者 | 備考 |
|---|---|---|---|---|
| TicketRegistered | 境界 | Ticketing | Board, Consultation | |
| TicketTransitioned | 境界 | Ticketing | Board, Archive, Doctor | from/to/理由を含む |
| SessionStarted / SessionEnded | 境界 | AgentDispatch | Ticketing, Board | SessionEnded は ErrorKind を含む |
| ReportSubmitted | 境界 | Ticketing（受付） | Verification | |
| ReportVerified | 境界 | Verification | Judgment, Board | 検証結果への参照を含む |
| VerdictSubmitted | 境界 | Judgment | Ticketing, Board, Consultation | |
| VerdictReversed | 境界 | Judgment | Ticketing, Consultation | 対象 VerdictId を含む |
| ArchiveBuilt | 境界 | Archive（ZipDeKure） | Doctor, Board | zip ハッシュを含む |
| HandoffGenerated | 境界 | Handoff | Consultation | |
| ContextRegenerated | 境界 | Consultation | Board | 生成スタンプを含む |
| ManualOperationPerformed | 境界 | Ticketing | Consultation, Doctor | 未確認管理の起点 |
| ForceOperationExecuted | 境界 | Ticketing | Doctor, Consultation | 承認文脈IDを含む |
| DelegationGranted / DelegationRevoked | 境界 | Ticketing | Consultation, Board, Doctor | 包括委任の付与・取消。委任IDと範囲・期限を含む |
| FailureLessonRecorded | 境界 | Ticketing | Consultation | 失敗経験（FR-T12）の記録通知。重要度を含む |
| VcsEventObserved | 境界 | Vcs | Board, Doctor | ブランチ作成・push 承認・PR/MR 等の観測事実 |
| ProjectInitialized | 境界 | Vcs（初期化ウィザード） | Board, Consultation | プロジェクト登録の起点 |
| TicketStalledDetected | 境界 | Doctor | Board, Consultation | 滞留の検出通知 |
| ServiceNodeStatus / CentralHubStatus | 基盤 | 常駐サービス基盤 | 常駐サービス群 | 初期化順序の協調（CentralHub 方式）。エンベロープ対象外 |

### 6.1 エンベロープ仕様と方向モデル（2026-11-10 確定）
ドメインスコープは3階層に入れ子になっている: 上位 = グループドメイン集合、中位 = グループ内のドメイン責任集合、下位 = 責任内のクラス集合。そして **Core には2つの文脈がある**:
- **責任内 Core**: 各ドメイン責任の中にある、その責任への出入りのゲートウェイ。
- **グループ Core**: 各ドメイングループの Core ドメイン責任が担う、グループへの出入りのゲートウェイ。

エンベロープは列挙型を中心に構成される:

| 項目 | 内容 |
|---|---|
| MessageType | enum。メッセージタイプ毎に定義する |
| DomainGroup | enum。全グループドメイン名をここに列挙する |
| DomainRole | enum。全グループの全ドメイン責任名をここに列挙する。あるグループに存在しない責任名もあり得るし、Core のようにどのグループにも存在する名前もある。経路の実キーは (DomainGroup, DomainRole) の組であり、Role 名だけでは一意にならない |
| MessageDirection | enum { In, Out, Inner, InGroup, OutGroup, InnerGroup, OtherGroup }。その脚（レッグ）における向き。発行時は Out（責任の外へ）または Inner（責任内） |
| serial | アプリ内シリアル番号（uint64、送信元 (group, role) 単位で単調増加。欠番は配送漏れの兆候） |
| unix_time | 発生時刻（UNIX 時間） |
| source / destination | 送信元と最終宛先の (DomainGroup, DomainRole)。ブロードキャストは宛先にその旨の標識を持つ |
| history | エンベロープヒストリ。中継のたびに {ゲートウェイ (group, role), 方向の遷移 from→to, unix_time} を追記する |
| correlation_id | 一連の処理を束ねるID（任意。応答の対応付けに使う） |
| payload | ペイロード本体。MessagePack で符号化したバイト列として保持する（§6.2） |

方向の意味と遷移表（遷移はこの表の範囲でのみ許可され、ゲートウェイが書き換える）:

| 方向 | 意味 |
|---|---|
| Inner | 責任内の移動（クラス→別クラス） |
| Out | 責任内クラス→責任内 Core（外へ出る脚） |
| InnerGroup | 同一グループ内の責任内 Core→別の責任内 Core |
| OutGroup | 責任内 Core→自グループのグループ Core |
| OtherGroup | グループ Core→他グループのグループ Core |
| InGroup | グループ Core→同一グループ内の責任内 Core |
| In | 責任内 Core→責任内クラス（入る脚。終端） |

| 現在の方向 | 遷移先 | 書き換える主体 |
|---|---|---|
| Out | InnerGroup | 発行側の責任内 Core（宛先が同一グループの場合） |
| Out | OutGroup | 発行側の責任内 Core（宛先が別グループの場合） |
| InnerGroup | In | 宛先の責任内 Core |
| OutGroup | OtherGroup | 自グループのグループ Core |
| OtherGroup | InGroup | 相手グループのグループ Core |
| InGroup | In | 宛先の責任内 Core |
| In | （終端。遷移なし） | |

中継規則:
1. ペイロードは中継で**変更しない**。ゲートウェイはエンベロープだけを更新（方向の書き換えとヒストリ追記）し、書き換えは専用メソッドでのみ行う。発行側と購読側はエンベロープを読み取り専用として扱う。
2. ルーティング判定（from と to の (group, role) から次の方向と中継先を決める処理）は、**ルーティング表（データ）と純粋な判定ロジックを Global ドメインに置き、各ゲートウェイがローカルで実行する**。実行時の常駐ルーティングサービスは置かない（単一障害点とブートストラップ問題を避けるため）。表の配布と版管理が必要になった時に限って Global の常駐を検討する。
3. ヒストリに同じゲートウェイが繰り返し現れる場合はループとして配送を止める。表外の方向遷移を試みた場合も同様に止め、いずれも doctor の検出対象とする。
4. 受信側の責任内 Core は (source, serial) の既見チェックで冪等化する（再 Pub や再送による二重配送の防御）。
5. ブロードキャストの展開は各ゲートウェイが担う（グループ内展開は責任内 Core／グループ Core、他グループ展開はグループ Core）。展開の事実はヒストリに残す。
6. 未知の MessageType / DomainGroup / DomainRole を含むメッセージは落とさず**デッドレター**へ回し、doctor が検出する（分散配置で版が混在する場合の規則）。
7. 応答（エコーバック）は方向を反転させず、宛先を送信元へ向けた**新しいメッセージ**として発行し、correlation_id で対応付ける。

### 6.2 統一メッセージ形式と発行ファクトリ（2026-11-10 確定）
- 境界メッセージの配送形式は**1種類の構造体**（以下 MvMessage）とする: エンベロープ＋ペイロード。ペイロードは共通インターフェイスを実装する型であり、構造体側は「型名＋MessagePack バイト列」として保持する。中継点はペイロードをデコードしない。
- **発行は型毎の static ファクトリ**で行う（例: `MvMessage.RegisterTicket(...)` がエンベロープ生成とペイロード生成を内包する）。発行側は業務パラメータだけを渡し、宛先や方向の初期値をファクトリが正しく設定することで、エンベロープの記載ミスを防ぐ。
- serial と unix_time はファクトリでは採番せず、発行直前に Publisher 側のヘルパーが打刻する（送信元単位の単調増加を一箇所で保証するため）。
- **Pub の単純化**: 発行側は MvMessage の Publisher を1つ使うだけになる。メッセージ型毎の Publisher は存在しない。
- **Sub の二段構え**:
  1. ゲートウェイとディスパッチャはエンベロープだけでフィルタリングする（宛先の group/role、MessageType、Direction）。ペイロードはデコードしない。
  2. 最終宛先の責任は、自分宛かつ自分が扱う MessageType だけを受け取り、責任内 Core から In で届いた時点で初めてペイロードを MessagePack でデコードして構造体を復元する。
- 狙い（ユーザーの実体験に基づく）: 通信経路が相手の特定クラスへ直接向かう形は、メッセージ型の増減・統廃合でカオスになる。経路とルーティング／ディスパッチ／フィルタリングを統一することで、型の追加・変更・削除・統合が局所化し、デバッグ追跡もヒストリで可能になる。面倒でも経路の遵守を優先する。

### 6.3 監視・バッファリング・分散配置
- **デバッグサービス（メッセージ監視）**: ゲートウェイと Global の中継点を通過する境界メッセージを、常駐のデバッグサービス（純粋 C# クラスのサービス）がロガーで記録する。記録点が中継点に集約されるため、ヒストリと突き合わせて後から時系列で分析でき、「どのような開発を進めようとしたか」まで辿れる。グループ内の事実はイベント表に永続化されるため、分析可能性はそちらでも担保される。
- **バッファリング（蓄積中継）**: ゲートウェイは、宛先が利用可能になるまでメッセージを蓄積し、利用可能になった時点でシリアル順を保って配送できる。蓄積のキー は宛先 (group, role)、上限と保持期限は設定値とし、溢れた場合は doctor の検出対象とする。
- **分散配置**: モジュール（グループ／責任）は実行マシンが異なる場合がある（例: 親はホストマシン、子はコンテナで IP が異なる）。その場合に高度化が要るのは OtherGroup の脚の伝送結合（プロセス間／マシン間）であり、グループ Core のゲートウェイが橋渡しを担う。メッセージの契約・方向モデル・経路規則は配置に依らず同一とし、伝送の詳細は後の設計事項とする。
- **実装済み（DEBUG-SERVICE、2026-11-20）**: `ResponsibilityGateway.Dispatch` と `GlobalMessageRelay.Forward` のローカル中継点で、グループ境界メッセージだけを常駐 singleton `BoundaryDebugService` がロガーと件数・保持期限付きメモリに記録する。時刻、方向、送受信 (group, role)、中継点・次ホップ、種別、serial/correlation/元時刻/history件数、MessagePack のサイズと SHA-256 を保持し、本文・抜粋は残さない。`Read` で時系列照会でき、書込・読取・状態参照時に期限を適用する。記録失敗は配送に伝播せず累積計数する。
- **バッファ保持期限・doctor 実装済み**: 宛先 (group, role) ごとの保留を、受信・Flush・状態参照時に蓄積時刻から期限判定する。期限切れは除去・計数し、配送は serial 順（同値は蓄積順）を保つ。容量超過と期限切れを `IDoctorHook` 経由で集計し、doctor の `gateway-buffer-drops` finding に件数を出す。記録ストアの件数/期限による eviction と記録失敗も `boundary-trace-drops` finding に出す。設定と既定値は `operations.md` を参照。タイマー／追加スレッドは使用しない。
- **OtherGroup 伝送の延期（2026-11-20 委任に基づく監査判断）**: 現在のどのデプロイにも第二マシンは存在せず、§7 の「必要性が確定」の前提は未成立である。`GlobalMessageRelay` は同一プロセス内の delegate 中継のみで、ネットワーク／プロセス間伝送は実装しない。分散伝送の詳細は引き続き後の設計事項とする。
- **ブロードキャストのレベル（メモ。詳細設計は必要になった時点で）**: ブロードキャストには文脈のレベルがある — Level1 クラス内、Level2 同一ドメイン責任内、Level3 グループ内、Level4 全グループ。ただしブロードキャスト自体は邪道寄りの手段であり、宛先を絞れる場合は使わない。現状の位置づけ: MessagePipe の Pub は送信側において元来ブロードキャストであり、受信側がエンベロープでフィルタリングして選別しているため、レベルは「フィルタの適用範囲」として暗黙に実現されている。境界側（Level3/Level4）で明示的な展開が必要になった場合は、§6.1 中継規則5（ゲートウェイが展開し、ヒストリに残す）の詳細化として設計する。今は頭の片隅に置く。

## 7. シリアライズ方針
- プロセス内: 基盤・局所メッセージは型付きレコードをそのまま受け渡す（シリアライズしない）。境界メッセージのペイロードは、形式を統一するためプロセス内でも MessagePack バイト列で保持し、最終宛先でのみ復元する（§6.2）。
- ファイル（ContextFiles / manifest / handoff）: JSON（System.Text.Json）。人間と AI が読めることが要件。
- プロセス間（将来）: MessagePack（MessagePipe.Interprocess）。必要性が確定するまで実装しない。

---
次工程: MV6 では Nyajesty の機能を本書の API とメッセージに割り当て、MV7 では KittenKitten のコマンドを同様に確定する。


## 追記（2026-11-15、DOCS-RECONCILE）: 実行契約と公開操作の照合

理由: §4.1 の「実在検証失敗時に DB を一切変更しない」は起動前 durable intent と両立しない。SUPERVISOR-RECOVERY の監査者による契約改訂（2026-11-15、boss は覆せる）を適用し、**tickets / baseline / 外部セッション本体 / 試行 / 既存 events / actors / 既存 meta の業務データは不変、execution 制御台帳には予約・拒否・放棄・不確定の履歴が追記され得る**と訂正する。CLI の文脈ファイル生成まで不変とする契約ではない。ID 未確定なら本体・試行・in_progress は作らず、baseline 準備値は intent に残す。project lock、uncertain の停止規則、手動解決は [MV4](MeOwVERsE_MV4_データ設計.md) の SUPERVISOR-RECOVERY 追記を正とする。

§4.1 の SpawnResult は ID 捕捉と Completion を分離し、Supervisor の cleanup / interrupt は試行が所有する正確な Run の `InterruptOwnedRun` を使う（SESSION-IDENTITY / SUPERVISOR-RECOVERY）。本体 raw ID は全履歴一意、resume は記録済みの同 ticket・owner・CLI の本体に試行を追加する。失敗を新規 spawn に置き換えない。

§2 のカタログを実装済みの操作で補足する（CLI 名は [運用手順](operations.md)）。Archive は build に加え preserve / restore、Document は capture / versions / restore（ARCHIVE-REBUILD / A-DOCS）、Execution は show / reconcile / resolve / resolve-legacy（SUPERVISOR-RECOVERY）、Context は明示 gc（CONTEXT-GC）、Anchor は init / checkpoint（TRUST-ANCHOR 第1段）を持つ。doctor は診断専用でこれらの修復・採取・GC を実行しない。

§3／§5 の MCP 実装名は KKT-0602 の allowlist どおり `pull_context / list_proposals / propose_instruction / submit_top_verdict / append_note`。概念上の submit_verdict は MCP では submit_top_verdict として公開し、JSON アダプターの submit_verdict と混同しない。接続 Actor と引数 Actor の一致、Active + top-level を検証する。pull_context は従属文脈を再生成するため ReadOnly=false。boss の受理・承認・worker 操作は公開しない。最終監査 accept は in_review を維持する（KKT-0205 / KKT-0208）。

§4.2 の API 行の内部 ID は設計契約であり、KKT-0304 の現物はインターフェイスと unsupported スタブである。HTTP transport・会話ストアは未実装なので、API worker の起動・継続を既実装として読まない（`OpenAiCompatibleWorkerAdapter` が api_adapter_not_supported を返すための注記）。

---

## 追記（2026-11-20、DOCS-RECONCILE 分類C 判断 C1）: Muse adapter

§4.2 の Muse adapter（MV9 U4）は、boss の 2026-11-18 決定どおり見送りを確定する。再評価条件は「公開ヘッドレス API の出現」のみとし、それまでは実行 actor の対象外（Claude Code／Gemini CLI の除外と同じ扱い）。本判断は 2026-11-20 の全件実装委任に基づく監査者の確定記録であり、新規実装は行わない。
