# 003000 datastoreとMewMew

バックアップは「戻せる組合せ」を別の障害領域へ保存する仕事です。project.db のハッシュ、アーカイブの台帳、閲覧用 snapshot があるだけでは、原ファイルの保存が済んだことになりません。

| 対象 | 保存する理由・復旧の範囲 |
|---|---|
| 各 `<datastore>/project.db` | チケット、events、Actor、判定、文書版、保全済み ZIP の原バイト等の正本。SQLite の整合世代として取得 |
| installation DB | 完成案件の場所、初期化の状態、legacy な switch 履歴、導入時 Actor。project DB の代用にはならない |
| MewMew 全体 | 指示・報告・Actions・Archive・Handoffs・project-plan 等の現物。未採取文書や自動収集外の成果物も含めて保存 |
| ContextFiles と `.context-generations/` | 現在公開中のリンクと参照先を対応させて保存。古い世代を使う読み手や当時の文脈の調査に必要 |
| `.mewmew-anchor/` と固定 `MewMew/anchor-projection.json` | 確定履歴と巻戻しを照合する資料。Git の履歴も含めて保全 |
| プロジェクトの Git・作業ファイル | DB 単独では作業ツリー、未採取文書、外部 remote の内容を丸ごと復元できないため |
| 道具の版と配置記録 | 対応する payload／コミット、DB・workspace・MewMew の絶対パス、取得時刻を結び付けるため |

SQLite は WAL（本体とは別の更新ログ）に変更が残る場合があります。稼働中の `project.db` 一個のコピーを成功したバックアップと扱いません。worker と旧バイナリを含む writer を停止・調整し、SQLite backup API 等で WAL の内容も反映した整合コピーを取得します。リポジトリには全体バックアップ用の `kk` コマンドや万能のコピー用スクリプトはありません。利用環境で確認済みの SQLite 対応手段を用い、その手段と結果を記録してください。付随ファイルを自己判断で削除して整合を作りません。

時期は、少なくとも版更新・移行・復旧・大きな整理の前を確保します。日常の間隔は「どれだけの更新なら失ってよいか」を boss と決め、重要な受理や成果物が増えた節目にも取得します。これは保守の運用判断であり、製品の自動実行間隔ではありません。取得成功だけでなく、別領域から読み戻せることを確認します。

復元試験は次のように進めます。

1. バックアップの版とパス対応表を読み、元案件への writer が動かない別の試験場所へ復元します。ContextFiles のリンクはコピー先の世代を指すか確認します。最初は再生成で過去の証拠を書き換えず、保存した現物を検査します。
2. 対応版の CLI で対象パスを全部明示します。

   ```sh
   kk --db /absolute/path/to/restore/datastore/project.db --workspace /absolute/path/to/restore --mew-mew /absolute/path/to/restore/MewMew --actor boss --json doctor
   ```

   復元コピーの登録済み Active Actor を使います。診断が読めることに加え、所見と元の記録を比べます。絶対パスのまま残る登録簿や実行制御の情報があるため、別配置で安全に業務実行できるとは仮定せず、移動の影響を切り分けます。
3. 復元コピーに対して[付録の共通指定](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)を設定し、`document versions Instructions/task.md` で採取済みの実在 ref と版を確認します。`document restore Instructions/task.md --version 1 --out /absolute/path/to/recovery/task.md` のように、親が存在し出力ファイルが未存在の試験先へ原バイトを出し、元の資料と照合します。ref と版は現物に合わせます。
4. 保全済み ZIP も `archive restore ARCHIVE-UUID` で試験します。出力先は記録済み zip_path なので、復元コピー内を指すことを先に確認します。一致する既存 ZIP は保持、不一致は上書き拒否となります。拒否は成功として数えず、差を保存して調査します。
5. 取得時刻、版、試験対象、所見、原バイトの一致、復元できなかった範囲を記録します。元案件の再開は監査者・Operator と調整します。

ContextFiles は現在の DB から `kk context` で再生成できますが、当時の古い文脈そのものを取り戻す操作ではありません。snapshot JSON も再出力できます。保全済み ZIP と採取済み文書は DB から戻せますが、未採取の文書・任意の作業成果物・Git 全体の回復は保証しません。

根拠: [運用手順の保全と復元](../../docs/operations.md)、[設計 MV4](../../docs/MeOwVERsE_MV4_データ設計.md)、[文書復元 CLI](../../src/Cli/Application/DocumentCommands.cs)、[ArchiveSnapshotStore](../../src/KittenKitten/Core/Infrastructure/ArchiveSnapshotStore.cs)。
