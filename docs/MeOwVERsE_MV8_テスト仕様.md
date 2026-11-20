# MeOwVERsE テスト仕様書（MV8 成果物）

版: v1.0（2026-11-09）
構成: (1) 要件トレーサビリティ (2) 欠陥回帰テスト (3) ドメインルールテスト (4) adapter 契約テスト (5) E2E シナリオ (6) 受け入れ基準。各テストに ID と合格の判定者（自動 / 監査者 / boss）を明記する。

## 1. 要件トレーサビリティ（FR → テスト）
| 要件 | テスト |
|---|---|
| FR-T01 遷移表 | T-DOM01（全遷移の網羅）, T-E2E01 |
| FR-T02 理由必須 | T-REG06, T-DOM02 |
| FR-T03 種別と完了条件 | T-E2E01（種別を変えた2周） |
| FR-T04/T05 依存と循環 | T-DOM03, T-DOM04 |
| FR-T06 採番 | T-DOM05 |
| FR-T07/T08 遷移制約と force | T-DOM01, T-E2E04 |
| FR-T09/T10 手動操作と伝播 | T-E2E06 |
| FR-T11/T12 委任とロールバック | T-E2E05 |
| FR-S01/S02 セッション確定性 | T-REG01, T-ADP01, T-ADP02 |
| FR-S03 ベースライン | T-E2E01（差分の帰属確認） |
| FR-S04 エラー分類 | T-ADP03（失敗モード別） |
| FR-S05 プローブ | T-ADP04 |
| FR-V01〜V03 claims と検証 | T-REG03, T-DOM06, T-E2E02 |
| FR-J01/J02 署名と覆し | T-REG04, T-DOM07 |
| FR-J03 差し戻し構造化 | T-REG08, T-E2E02 |
| FR-J04 2段判定と受理権限 | T-DOM08, T-E2E01 |
| FR-R01〜R03 登録簿と権限 | T-DOM08, T-ADP04 |
| FR-M01〜M03 アーカイブと handoff | T-REG07, T-E2E03 |
| FR-C01〜C04 文脈と口 | T-E2E03, T-E2E07 |
| FR-D01/D02 doctor と滞留 | T-DOM09, T-E2E08 |
| FR-G01〜G06 開発マイルストンと VCS | T-E2E09 |
| FR-G07〜G10 初期化と分離 | T-E2E10, T-DOM10 |
| NFR-01〜06 | T-E2E08（オフライン動作）, T-DOM10, 依存一覧の照合（監査者） |

## 2. 欠陥回帰テスト（旧 TaskSystem の欠陥 D1〜D9 が再発しないこと）
| ID | 対象 | 手順の要点 | 合格条件 | 判定者 |
|---|---|---|---|---|
| T-REG01 | D1 | fake CLI がセッションIDを返さない／化けたIDを返す設定で spawn する | spawn が失敗し、チケットは in_progress に入らない。化けたIDでの resume は DB を変更せず失敗する | 自動 |
| T-REG02 | D2 | 一連の作業後に handoff を生成し、新セッション役が handoff だけで状況を要約する | 要約が DB の実状態と一致する（監査者が照合） | 監査者 |
| T-REG03 | D3 | 実在しない対象を含む claims、数値の合わない claims を提出する | 検証で不一致として弾かれ、検証結果に実測値が残る | 自動 |
| T-REG04 | D4 | 判定を登録→覆す。署名要素を欠いた判定の登録を試みる | 欠けた判定は登録できない。覆しは対象IDと理由なしに登録できない。チェーン検証が通る | 自動 |
| T-REG05 | D5 | boss でない担当者で発行承認・最終受理・取り消しを試みる。承認グラントなしの受理も試みる | 全て拒否される | 自動 |
| T-REG06 | D6 | 理由なしで failed / cancelled への遷移を試みる | 全て拒否される | 自動 |
| T-REG07 | D7 | アーカイブ後にファイルを1つ改変し doctor を実行する | 不整合（ハッシュ不一致）が検出される | 自動 |
| T-REG08 | D8 | 理由コードなしの差し戻しを試みる。同一理由で2回連続差し戻す | 1回目は登録できない。2回目でエスカレーション警告が出る | 自動 |
| T-REG09 | D9 | MewMew 側のファイルを手で書き換え、再生成と doctor を実行する | 正本（DB）との差異として検出される | 自動 |

## 3. ドメインルールテスト（集約単位）
| ID | 対象 | 合格条件 | 判定者 |
|---|---|---|---|
| T-DOM01 | 遷移表の網羅 | 11状態×11状態の全組合せで、許可遷移だけが成功する | 自動 |
| T-DOM02 | on_hold の復帰先 | 保留前の状態以外へ復帰できない | 自動 |
| T-DOM03 | blocks の順序 | 先行が accepted でない後続を ready にできない | 自動 |
| T-DOM04 | 循環検出 | 直接・間接の循環を含む一括登録が全件ロールバックされる | 自動 |
| T-DOM05 | 採番の一意性 | 並行気味の登録でも ID が重複しない | 自動 |
| T-DOM06 | 集合一致の検証器 | 過不足の双方を検出する | 自動 |
| T-DOM07 | ハッシュチェーン | 途中の Verdict を改変すると doctor が検出する | 自動 |
| T-DOM08 | 権限モデル | boss フラグと excluded の担当者に対する割当・操作が全て拒否される | 自動 |
| T-DOM09 | 滞留検出 | 意図的に遷移漏れ状態を作ると滞留として提示される | 自動 |
| T-DOM10 | 分離原則の検査 | プロジェクト固有名称の混入チェックが、混入させた実験で検出できる | 自動 |

## 4. adapter 契約テスト（fake と実 adapter で同一のテスト群を使う）
fake adapter は、実 CLI の振る舞い（正常終了、認証失敗、上限、ハング、モデル不在、文脈超過）を再現するスクリプト群として用意する。

| ID | 対象 | 合格条件 | 判定者 |
|---|---|---|---|
| T-ADP01 | spawn の契約 | セッションIDが確定記録され、取れない場合は失敗が返る（例外で落ちない） | 自動 |
| T-ADP02 | resume の契約 | 記録済みIDでのみ継続でき、別セッションへ付かない | 自動 |
| T-ADP03 | エラー分類 | 失敗モード毎に正しい ErrorKind に分類される（auth は再試行されない、quota は保留化） | 自動 |
| T-ADP04 | probe の契約 | バージョン・認証状態・モデル一覧が取得され、登録簿にスナップショットが残る | 自動 |
| T-ADP05 | モデルの固定 | 指定モデルが不在の場合、別モデルで続行せず model_unavailable で失敗する | 自動 |

## 5. E2E シナリオ（fake adapter で全周回す）
| ID | シナリオ | 合格条件 | 判定者 |
|---|---|---|---|
| T-E2E01 | 正常系フルループ: 一括登録→spawn→report→Stage1→最終監査→受理→ZipDeKure 構築 | 全遷移と記録が揃い、アーカイブの manifest と実ファイルが一致する | 自動＋監査者 |
| T-E2E02 | 差し戻しループ: 不一致 claims→差し戻し（理由つき）→resume→修正 report→合格 | 同一セッションで再開され、差し戻し理由が文脈に同梱される | 自動 |
| T-E2E03 | 交代: 作業途中で handoff→新セッションが理解度確認→再開 | 再開点が一致し、未完チケットを取りこぼさない | 監査者 |
| T-E2E04 | force: 承認文脈あり／なしの双方で表外遷移を試みる | なしは拒否され、ありは承認者・理由つきで記録される | 自動 |
| T-E2E05 | 包括委任とロールバック: 委任発行→委任下で受理まで進行→意図的失敗→ロールバック→失敗経験の記録 | 委任IDが全実行に残り、ロールバック後に失敗経験が文脈へ含まれる | 自動＋boss |
| T-E2E06 | boss 手動操作: Nyajesty から手動遷移→文脈再生成→監査側が未確認表示を確認して acknowledge | 未確認の間は明示され、確認後に消える | 監査者 |
| T-E2E07 | トップレベル口: pull_context→propose_instruction→submit_verdict の一往復 | worker への直接操作なしに監査が完結する | 監査者 |
| T-E2E08 | 障害系: ネットワーク切断下での登録・検証・判定、doctor の一式 | worker 実行以外が動作し、診断が実状態と一致する | 自動 |
| T-E2E09 | VCS 連携: 開発マイルストン作成→チケットブランチ→PR/MR 作成（テスト用 repo）→マージ（節目承認つき） | vcs_links に全経緯が残る | 自動＋boss |
| T-E2E10 | プロジェクト初期化: 空の状態からウィザードで新規プロジェクトを作成 | clone、submodule、ミャーミャー、MewMew、初期ブランチが揃い、最初のチケットが登録できる | boss |

## 6. 受け入れ基準（ドッグフーディング）
- 上記の自動テストが全て通り、監査者判定の項目が全て確認された状態で、MeOwVERsE 自身の残りの実装チケットを MeOwVERsE に登録して回し始める（移行の開始）。
- 移行後1つの開発マイルストンを完走できたら受け入れ完了とする。完走の判定は boss。
- 受け入れ前に見つかった不具合は、欠陥としてチケット化し、回帰テストへ追加してから直す（テスト仕様自体が育つ運用）。

---
次工程: MV9 で実装チケットへの分解とブートストラップ手順を確定し、設計フェーズを閉じる。


## 追記（2026-11-15、DOCS-RECONCILE）: 回帰契約と実装テストの対応

理由: T-REG01 の「化けた ID の resume は DB を変更せず失敗」は SUPERVISOR-RECOVERY の契約改訂に合わせ、**業務データ不変、execution 制御履歴は追記可能**と読み替える。baseline は起動受理時に確定し、ID 捕捉失敗時は tickets.baseline_json=NULL のまま intent に準備値を保持する。根拠は MV4 の同チケット追記と `ExecutionSupervisorTests.InvalidResumePreservesBusinessDataAndAppendsControlHistory` / `FailedCaptureLeavesReadyWithoutSession`。旧契約へ戻すためのテスト緩和は行わない。

| 既存要件／仕様 | 追加済みの回帰検証 | 根拠チケット |
|---|---|---|
| FR-T07 / FR-S02、T-DOM01 / T-E2E02 | rejected → in_progress は記録済み session 参照必須、同一本体への resume で試行追加 | KKT-0208 / SESSION-IDENTITY |
| FR-S01〜03 | ID 再利用・所有者衝突拒否、旧行・署名の移行保持、起動前停止・競合・uncertain の遮断と明示解決 | SESSION-IDENTITY / SUPERVISOR-RECOVERY |
| FR-R01〜03 | system seed、衝突 rollback、担当・判定・boss 等からの排除、read-only 診断 | SYSTEM-ACTOR / SystemActorTests |
| FR-M02、T-REG07 / 09 | 整合 WAL backup 単独から原 ZIP bytes の回復、BLOB 改変拒否、文書版の採取・指定版復元 | ARCHIVE-REBUILD / A-DOCS / ArchiveRebuildTests / DocumentVersionTests |
| FR-J01〜02 / FR-D01 | DB 履歴の確定 prefix とローカル anchor の照合、末尾削除・協調改変・部分行の検出 | TRUST-ANCHOR / TrustAnchorTests |
| FR-C03 | current・最新世代・更新猶予の保護、dry-run 不変、公開と GC の排他、未知項目・symlink 拒否、trash 回収 | CONTEXT-GC / ContextGcTests |

自動テストの通過だけで §5 の監査者／boss 判定や §6 の実運用受け入れ完了を宣言しない。
