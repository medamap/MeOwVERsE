# MeOwVERsE Nyajesty 機能定義書（MV6 成果物）

版: v1.0（2026-11-09）
位置づけ: Nyajesty の画面と振る舞いを定義し、各機能を MV5 のサービス層 API とメッセージへ割り当てる。Nyajesty は KittenKitten の DB を直接読まない（コンテキストマップの取り決め）。表示用の読み取りモデルはメッセージ購読で保持し、詳細取得と変更はサービス層 API 経由で行う。

## 1. 前提と制約
- ローカル Web UI として単一マシンで動作し、外部に公開しない（localhost のみ）。
- 利用者は主に boss。監査者（スタイル2 の Muse）は Nyajesty を経由せずサービス層へ直接アクセスしてよいが、Nyajesty の画面が提供する情報は同じ API から得られるものでなければならない（情報の二重化をしない）。
- Nyajesty 内部でも層規律を守る: 画面（Presentation）はメッセージングと API クライアントだけで振る舞い、KittenKitten の内部を直接参照しない。
- boss の手動操作は Nyajesty が主要な入口になる（FR-T09）。操作は全てサービス層を経由する。

## 2. 画面・機能一覧
### 2.1 ボード（Board）
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| チケット一覧 | 状態別の列（11状態）でチケットをカード表示。担当・種別・差し戻し回数を併記 | 初期表示: Ticket.list。更新: TicketTransitioned 等のメッセージ購読で読み取りモデルを更新 |
| 依存の可視化 | blocks の関係をカード間の結線またはバッジで示し、先行が未 accepted の後続を「待ち」と明示 | Ticket.list の relations を描画 |
| 滞留の警告 | 滞留チケット（遷移漏れ・長時間同状態）を目立つ色で警告 | Doctor.list_stalled ＋ TicketStalledDetected 購読 |
| 未確認の手動操作バナー | 未確認の boss 手動操作がある間、画面上部に常時表示 | Doctor.list_unacknowledged_manual_ops |
| 絞り込み・検索 | 状態・担当・種別・キーワードで絞り込み | 読み取りモデル内の処理（API 追加なし） |

### 2.2 チケット詳細
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| 概要表示 | 指示書、状態、担当、関係、ベースラインの要約 | Ticket.get |
| 経緯タイムライン | イベント列（遷移・force・手動フラグつき）を時系列表示 | MV5 への差し戻し事項 §4-1（list_events の追加） |
| レポートと検証 | レポート本文、claims と検証結果の対照表（不一致を明示） | Report.get |
| 判定履歴 | 署名付き判定の一覧。覆しの連鎖（誰の判定を覆したか）を辿れる | Verdict.list_verdicts |
| セッション履歴 | 実行セッションの一覧（CLI・モデル・セッションID・エラー分類） | Ticket.get に含む |
| アーカイブ | ZipDeKure のアーカイブ一覧と manifest の表示、zip の取得 | Archive.list / get_manifest（zip の受け渡しは §4-2） |
| boss の操作パネル | 遷移ボタン（遷移表で可能なものだけ活性）、force（承認文脈を選んで実行）、最終受理、取り消し | Ticket.transition / force_transition / Verdict の受理操作。実行者は boss として記録され、手動フラグが付く |

### 2.3 指示パッケージ（オペレータ支援）
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| パッケージ生成 | 対象チケット群から、オペレータへ渡す指示パッケージ（貼り付け用）を組み立てて表示・コピー可能にする | Context 系と Ticket.get の組み合わせ。生成規則の詳細は MV7 の prompt 機能定義と合わせる |
| 提案置き場の表示 | トップレベルからの propose_instruction の一覧と状態（未登録／登録済み） | Consult の提案取得（§4-3） |

### 2.4 相談パネル（Consultation）
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| 文脈プレビュー | 現在の ContextFiles の内容と生成スタンプ（時刻・最終イベントID）を表示。再生成ボタン | Context.get_context / regenerate_context |
| 相談の実行（スタイル3 用） | CLI トップレベルへ文脈を渡し、応答（判定・指示・申し送り）を取り込んで表示 | Consult の4操作。スタイル2 では Muse が直接行うため、本パネルは記録の閲覧が主 |
| 申し送り | append_note の入力と、MemoryItem の重要度順一覧 | Memory.append_memory / list_memory |

### 2.5 交代（Handoff）支援
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| handoff 生成と表示 | 交代パッケージの生成、内容の確認、受け渡し先への提示形式（フォルダ／zip） | Context.generate_handoff |
| 理解度チェック支援 | 新セッション側の確認項目（目的・原則・再開点の要約入力欄）を表示し、結果を記録 | HandoffService.Confirm により events の HandoffConfirmed へ記録 |

追記（2026-11-13、KKT-0603／KKT-0405 の実装判断反映）: 理解度確認の正本は `HandoffConfirmed` イベントとし、生成パッケージの manifest hash・Actor・新 session と結び付ける。Memory への別記録・投影は現実装では行わない。証拠との対応を二重管理せず、MemoryItem.kind（decision/fact/summary/note）とも整合させるため、従来の「Memory.append_memory に種別=理解度確認」を訂正した。トップ判定の提出は `HandoffService` の `audit_ready` を必須とし、対象チケットの最新パッケージ・Actor・提出 session が一致する確認を要求する。確認後も生成時点以降の新しい報告などの対象チケットのイベントや新しい手動操作があれば `stale` として、書き込み前に拒否する。CLI・MCP・JSON アダプター・直接サービス呼び出しに適用し、boss の迂回も設けない。再生成→読了→確認が解除手順となる。要約内容の自動採点は行わない。監査前の照合と手動操作の確認解除との違いは [運用手順](operations.md#handoff-と理解度確認) を参照。

### 2.6 健全性（Doctor）パネル
| 機能 | 内容 | 実装の割り当て |
|---|---|---|
| 診断結果 | 三者整合・孤児文書・CLI バージョン警告の一覧 | Doctor.diagnose |
| 手動操作の確認 | 監査者／オペレータが手動操作を確認済みにする | Doctor.acknowledge_manual_op |

## 3. Nyajesty ドメイン群の層配置
| ドメイン | Presentation | Application | Infrastructure | Domain |
|---|---|---|---|---|
| Board | ボード画面、詳細画面 | 読み取りモデルの集約サービス（常駐。メッセージ購読で更新） | サービス層 API のクライアント | 表示用読み取りモデル、絞り込み条件 |
| Consultation | 相談パネル、文脈プレビュー | 文脈組み立ての支援、相談セッションの管理 | ContextFiles の読み取り、CLI トップの起動（スタイル3） | 文脈の構成要素、重要度の扱い |
| Handoff | 交代支援画面 | handoff 生成の実行支援 | パッケージの書き出し | 確認項目の定義 |

## 4. MV5 への差し戻し事項（本 MV で発見した不足）
1. **Ticket.list_events** の追加: 詳細画面の経緯タイムライン用に、チケットのイベント列を取得する読み取り操作が要る。
2. **Archive の成果物受け渡し**: zip 本体の取得方法（パス提示か、ダウンロードか）を MV7 で確定する。Nyajesty はパスの提示で足りる見込み。
3. **Consult.list_proposals** の追加: 提案置き場の一覧取得。
上記は MV5 の操作カタログへ追記して解消する（プロトコルの変更は「追加のみ」の原則に適合）。

## 5. 作らないもの
- 複数ユーザーの同時利用、ログイン認証（ローカル単一利用のため）。
- スマートフォン専用画面（初期は Mac のブラウザ対象。閲覧のみの簡易表示は将来の余地として残す）。
- Nyajesty 独自のデータ保存（読み取りモデルは再生成可能なキャッシュに限る）。

---
次工程: MV7 で KittenKitten 側のコマンドと内部処理を、本書と MV5 に整合させて定義する。


## 追記（2026-11-15、DOCS-RECONCILE）: アーカイブ取得と診断の現行範囲

理由: §4-2 の成果物受け渡しを保留のまま読ませないため、KKT-0404 の `BoardApiClient.Get` で確定した表示を補足する。チケット詳細はアーカイブ一覧の ZipPath を取得先として提示し、ZIP 内 manifest を表示する。ZIP の HTTP ダウンロード機能を実装したという意味ではない。

Doctor パネルと CLI は同じ診断を使い、ARCHIVE-REBUILD / A-DOCS の保全・文書版不整合、SYSTEM-ACTOR の seed、TRUST-ANCHOR 第1段、SUPERVISOR-RECOVERY の不確定実行、CONTEXT-GC の trash も読み取り専用で報告する。パネルで自動復元・アンカー発行・実行解放・GC を行うものではない。明示操作は [運用手順](operations.md) を参照する。§2.5 の HandoffConfirmed を正本とする KKT-0603 の訂正は維持する。
