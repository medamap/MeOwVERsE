# MeOwVERsE KittenKitten 機能定義書（MV7 成果物）

版: v1.0（2026-11-09）
位置づけ: KittenKitten の操作をコマンド単位で定義する。全コマンドはサービス層 API（MV5）への皮であり、入出力は人間向け表示と AI 向け JSON（--json）の2形式を持つ。全コマンドは実行者（--actor、既定は環境設定）を伴う。

## 1. コマンド定義
### 1.1 土台
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk init` | マシン側の初期設定（本体 DB の生成、プレフィックス既定値、設定ファイル）。プロジェクトではなく本体の初期化 | 遷移なし |
| `kk project init` | プロジェクト初期化ウィザード（FR-G07): プラン受け取り→repo 用意→clone→submodule 配置→ミャーミャー生成→MewMew 生成→初期ブランチ作成。各段で節目の承認 | プロジェクト登録簿へ追加 |
| `kk project list / mark / switch` | 一覧、root marker の作成、legacy・情報用の切替履歴（対象は root marker／明示 DB／`--project` から解決） | 遷移なし |

### 1.2 チケット操作
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk register` | チケット単発登録（種別、指示書、担当、関係、開発マイルストン所属）。依存の循環検出つき | → new |
| `kk register-batch` | 定義ファイルからの一括登録。全体の循環検出を通らなければ全件ロールバック | → new（複数） |
| `kk list` | 一覧（状態・担当・開発マイルストンで絞り込み、--json 対応） | 読取り |
| `kk show` | 詳細（指示書、関係、セッション、レポート、判定、イベント、VCS 連携） | 読取り |
| `kk ready` | 依存解消の確認の上で ready 化 | new → ready（blocks 未 accepted なら拒否） |
| `kk hold / unhold` | 保留と復帰（理由必須。質問は理由=question として扱う） | → on_hold / 復帰 |
| `kk cancel` | 取り消し（boss のみ） | → cancelled |
| `kk force` | 遷移表外の状態変更（--to、--reason、--auth ＝承認文脈ID が必須） | 任意（force_operations に記録） |

### 1.3 実行
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk spawn` | worker の起動。ベースライン記録→adapter.Spawn→セッションID確定捕捉→記録。捕捉失敗時は起動を失敗として扱う | ready → in_progress |
| `kk resume` | 記録済みセッションへの継続（差し戻し後の再開、中断からの復帰） | rejected / interrupted → in_progress |
| `kk interrupt` | 実行中セッションの中断要求 | in_progress → interrupted |
| `kk probe` | 担当者（CLI）のプローブ実行と登録簿スナップショットの更新 | 遷移なし |

### 1.4 報告・検証・判定
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk report` | レポート登録（自由文＋claims）。登録と同時に verifier が走り、検証結果を添付 | in_progress → processed（検証不一致でも processed には進むが、検証結果が不合格を示す。進めないのは「未検証」の状態） |
| `kk review` | Stage 1 確認の登録（オペレータ） | processed → in_review |
| `kk verdict` | 判定の登録（最終監査／覆し。署名要素＝判定者・モデル・セッション・理由が必須。覆しは --reverses 必須） | in_review → accepted / rejected / failed |
| `kk accept` | boss の最終受理 | in_review → accepted（boss のみ。FR-J04）。**boss のターミナル手打ちは必須ではない**（§1.4.1） |

#### 1.4.1 boss 権限操作の実行経路（accept / cancel / force 等に共通）
RQ-B02（boss はコマンドを叩かない）のとおり、boss 権限操作にターミナル操作は要求しない。経路は3つ:
1. **Nyajesty の操作パネル**（主経路）: boss 本人がローカル画面で実行する。実行者=boss としてそのまま記録される。
2. **チャットでの承認グラント**: boss が監査者（Muse 等）へチャットで「受理してよい」と指示した場合、その指示を根拠に承認グラント（対象・範囲・単発／期限を記録した承認レコード）が発行され、オペレータはグラントIDを指定して操作を実行する。グラントのない boss 権限操作は、他担当者は実行できない（--actor boss の自称だけでは通さない）。
3. **ターミナルでの直接実行**（任意）: boss が望めば kk を直接叩いてもよいが、必須経路ではない。
承認グラントは force の承認文脈（ForceAuthorization）と同じ仕組みで管理し、対象操作の種類を区別する。

注: `kk report` の検証不一致の扱い: 「未検証を通さない」（FR-V02）と「不一致を監査に見せる」ことの両立として、検証そのものが実行されたレポートだけが processed に進み、不一致の claim は検証結果として明示される。監査は不一致を理由に差し戻す。

### 1.5 連携・生成
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk archive` | ZipDeKure によるアーカイブ構築（通常は各アクション完了時に自動実行。本コマンドは再構築・手動実行用） | 遷移なし |
| `kk context` | ContextFiles の再生成（通常は常駐サービスがイベント駆動で実行。本コマンドは手動再生成用） | 遷移なし |
| `kk handoff` | handoff パッケージの生成 | 遷移なし |
| `kk prompt` | オペレータ指示パッケージの生成。対象チケットの指示書、requires_info の成果物、関連文脈を、貼り付け可能な1つのコードブロック形式に組み立てる | 遷移なし |
| `kk milestone` | 開発マイルストンの作成・一覧・終了 | 遷移なし |
| `kk vcs` | VCS 連携操作（branch 作成、PR/MR の作成と状態取得、マージ）。push とマージは節目の承認を経る | 結果を vcs_links と events に記録 |
| `kk wizard` | 節目ウィザードの表示と実施（対象の節目を引数に取る。自動検出は常駐サービスと doctor が担う） | 判断を events に記録 |

### 1.6 検査
| コマンド | 機能 | 状態遷移・備考 |
|---|---|---|
| `kk doctor` | 三者整合（DB・ファイル・MewMew)、判定チェーン検証、docs 孤児検出、CLI バージョン警告、滞留一覧、未確認手動操作、boss 提示が必要な節目（ProjectStart / MilestoneStart / MilestoneEnd）通過の未提示検出、固有名称の混入チェック（プロジェクト側の検査として）。TicketStart / TicketComplete / BeforeMerge / BeforeDelivery は記録のみで未提示検出の対象外。全種類の検出・一覧・任意提示は維持する（[運用手順](operations.md)） | 読取り |

## 2. 状態遷移とコマンドの対応表
| 遷移 | 起こすコマンド |
|---|---|
| （作成）→ new | register / register-batch |
| new → ready | ready |
| ready → in_progress | spawn |
| in_progress → processed | report |
| processed → in_review | review |
| in_review → accepted | verdict / accept |
| in_review → rejected | verdict（理由コード必須） |
| in_review → failed | verdict（理由必須） |
| rejected → in_progress | resume |
| in_progress → interrupted | interrupt |
| interrupted → in_progress | resume（同一セッションのみ） |
| 各状態 → on_hold / 復帰 | hold / unhold |
| 各状態 → cancelled | cancel（boss のみ） |
| 表外の全て | force（承認文脈必須） |

## 3. 内部処理（コマンドの背後）
- **verifier**: claims の種類ごとに検証器を持つ（存在・行数・ハッシュ・集合一致・許可コマンド再実行）。許可コマンドは allowlist 定義ファイルで管理する。検証は ReportSubmitted メッセージで起動される常駐処理としても動く（コマンド実行と二重にならないよう、登録時に同期実行し結果を確定させる方式を正とする）。
- **ZipDeKure の構築手順**: ステージングへ収集 → manifest 生成（全ファイル SHA-256）→ DB 記録との照合 → zip 化して Archive へ配置 → ステージング削除。失敗時はステージングを残し doctor が報告する。
- **文脈の再生成**: ContextRegenerated を駆動する常駐サービスが、状態遷移・判定・手動操作のイベントを購読し、ContextFiles を再生成する。生成スタンプ（最終イベントID）で鮮度を保証する。
- **supervisor（常駐サービス）**: セッションの生存監視、quota 到達時の保留化、滞留の検出（TicketStalledDetected の発行）を担う。起動と初期化は CentralHub 方式（優先順つき）に従う。
- **節目の検出**: 状態遷移と VCS イベントから節目を判定し、誘導プロンプトの提示対象を提示する。提示は Nyajesty と kk wizard の双方から可能。

## 4. チケット種別ごとの完了条件（FR-T03 の具体化）
| 種別 | 完了条件 |
|---|---|
| implement | claims（変更ファイル集合・ビルド／テスト結果）が検証を通り、判定で accepted |
| survey | 成果物はレポートのみ。claims は「調査対象の実在確認」に置き換える |
| question | 回答がレポートに含まれ、監査者が内容を確認して accepted |
| design | 設計文書が docs 体系へ索引登録され、boss の承認判定で accepted |
| debug | 原因と修正の claims（再現手順の実行結果を含む）が検証を通る |
| document | 文書が索引登録され、リンク切れ等の検査を通る |
| chore | 指示書に列挙した作業項目の完了 claims が検証を通る |

## 5. KittenKitten ドメイン群の層配置
| ドメイン | Presentation | Application | Infrastructure | Domain |
|---|---|---|---|---|
| Ticketing | kk コマンド群 | 登録・遷移のユースケース | DB リポジトリ、イベント記録 | Ticket 集約、遷移表、関係、ベースライン |
| Verification | report の検証結果表示 | 検証の実行 | ファイル読み取り、許可コマンド実行 | Claim、検証結果 |
| Judgment | verdict の表示 | 判定の登録・覆し | 台帳の永続化 | Verdict、ハッシュチェーン規則 |
| AgentDispatch | spawn 等の表示 | 実行の管理、supervisor | adapter 実装（CLI 起動は ProcessX)、プローブ | adapter 抽象、エラー分類 |
| Registry | probe の表示 | 登録・更新 | プローブの実行 | Actor、能力スナップショット |
| Archive | archive の表示 | ZipDeKure の構築実行 | zip とファイル操作 | Manifest、配置規則 |
| Doctor | doctor の表示 | 診断の実行 | DB・ファイルの読み取り | 診断項目の定義 |

## 6. 作らないもの
- GUI からの直接の DB 編集（全てサービス層経由。FR-T09 の担保）。
- コマンドの対話モード（対話は Nyajesty とウィザードが担う。kk は単発実行に徹する）。
- worker の自動再試行ループ（再試行は判断を伴う操作として resume / spawn で明示する）。

---
次工程: MV8 で本書までの全要件に対するテスト仕様を設計する。


## 追記（2026-11-15、DOCS-RECONCILE）: CLI の現行動作の訂正

理由: §1.4／§2 の verdict による accepted と、FR-J04 の boss 最終受理を区別する。KKT-0205 / KKT-0208 の確定実装では `verdict --result accept` は最終監査意見を追記して in_review を維持し、reject / fail のみ rejected / failed へ遷移する。§2 の `in_review → accepted` を起こすコマンドは `accept` と訂正する。有効な包括委任による受理も最終監査 accept と範囲・期限の検証を要し、委任 ID を記録する（KKT-0504）。

§1.3 の spawn は起動前に intent を予約して baseline を準備し、ID 捕捉後の受理 transaction で baseline・本体・試行・状態・event を確定する（SUPERVISOR-RECOVERY）。§3 の supervisor はプロジェクト単位の singleton で、foreground CLI が worker 完了まで所有する実装である。再起動後に自動で worker を起動・再接続する常駐 daemon を意味しない。`supervisor_busy / recovery_required` と手動復旧の契約は [MV4](MeOwVERsE_MV4_データ設計.md) を参照する。

追加済み CLI は `force-grant`、`transition`、`handoff-confirm / handoff-status`（KKT-0207 / KKT-0402）、`project`（KKT-0503）、`delegation / rollback`（KKT-0504）、`archive preserve / restore`（ARCHIVE-REBUILD）、`document capture / versions / restore`（A-DOCS）、`anchor init / checkpoint`（TRUST-ANCHOR）、`execution show / reconcile / resolve / resolve-legacy`（SUPERVISOR-RECOVERY）、`context gc`（CONTEXT-GC）。全サブコマンドの索引は [README](../README.md#コマンド一覧)、引数と保護規則は [運用手順](operations.md) に置く。

未実装を既実装と誤読しないための注記: §1.3 の `kk probe <actor>` と §1.5 の `kk prompt <ticket>` は現 CLI に登録済み。前者は `actor probe` と同じ ProbeActor・登録簿更新経路、後者は InstructionProposalService の共通プロンプト生成経路を使用する。§1.5 の自動 archive は `report / review / verdict / accept` の成功コミット後に配線済み（AUTO-ARCHIVE）。既存の report / verdict UUID に由来する action token ごとに、処理した報告本文と生成レコード JSON を同じ ZipDeKure 経路で保全する。失敗しても確定した操作は取り消さず、成功出力の独立した `archive_warning` フィールドで通知する。`archive <ticket> --action <action_token> --files ...` がリトライ経路で、同じ token の既存 archive は再利用する。正確なファイル集合と操作手順は [運用手順](operations.md#アーカイブと文書の保全・復元) を参照する。他のアクションへの自動配線、指示・差分・任意の証拠の網羅的収集は FR-M01 の残範囲であり、この4コマンドの実装をもって全体達成とはしない。

---

## 追記（2026-11-20、DOCS-RECONCILE 分類C 判断 C3）: 「登録」「正式指示発行」と受理グラント

§1.4.1 および MV2 RQ-B01／MV3 FR-R03 の意味を現行モデルで確定する: 「登録」＝登録済み actor の存在検査、「正式指示発行」＝boss 承認済み提案のみが発行できる、受理（accept）＝boss 本人または範囲つき包括委任による。単発受理グラントは新設しない — 範囲つき受理は既存の委任機構が既に担っており、二重の仕組みは監査の追跡性を下げる。force 用グラントは force 操作専用のまま。本判断は 2026-11-20 の全件実装委任に基づく監査者の確定記録である。
