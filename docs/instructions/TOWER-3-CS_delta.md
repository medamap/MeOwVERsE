# TOWER-3-CS 差分指示 (MCT-0023、再駆動)

前セッション（ses_d89421ea…）はギャップ分析を終えたところで、リポジトリ外のファイル調査（NuGet キャッシュ内の DLL 検査）が権限で拒否され、変更ゼロのまま終了した。本指示はその続きであり、必要な ground truth はここに埋め込む。**リポジトリ外のファイルを調査しないこと**（DLL の strings 検査などは禁止。必要な事実は以下に全部ある）。

対象指示書は `docs/instructions/TOWER-3-CS_instruction.md`（内容は変わらない）。以下は前セッションが確定させた分析結果である。

## 前セッションで確定した事実（再調査しないこと）

1. **C# 側の即時トランザクションの取り方**: Microsoft.Data.Sqlite 10.0.15 には `SqliteConnection.BeginTransaction(bool deferred)` オーバーロードがあり、`deferred: false` が `BEGIN IMMEDIATE`（読みの前に書き込みロックを取る）に対応する。これを使う。
2. **フェンシングは PushService 側では既に汎用**（`Entry.ClaimEpoch()` を見て種類を限定せず検査している）。残るのは lease-extend 側への適用。
3. 直す対象は TOWER-3-CS 指示書の5項目: (1) lease-extend 新設（conformance.md §7.3 の決定形）(2) claimOldestCandidate 相当の原子的 claim（1トランザクション＋即時ロック）(3) 短絡の宛先・スコープ判定と複数リース走査 (4) epoch を持つ全操作へのフェンシング (5) 期限切れフックの意味（保持中のリース全件を期限切れにする、PHP と同一）。
4. PHP 側の実装と報告（`src/TowerPhp/`、`docs/instructions/TOWER-3-PHP_worker-report.md`）が写しの正本。

## 進め方

- 上記の分析を前提に、**いきなり実装に入る**。追加の調査はリポジトリ内のファイル読みだけにする。
- 完了条件は元指示書どおり: 新規 DB で適合 **80/80**、並列プローブ相当（16並列で 16項目・16 epoch、重複なし）、`--self-test` 240/240、全スイート全合格、`docs/instructions/TOWER-3-CS_worker-report.md` への報告。
- すべての bash は `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。dotnet には `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US` を付ける。
- コミット・push・マージはしない。途中で止まる場合は同報告ファイルへ進捗と残りを書いてから止まること。
