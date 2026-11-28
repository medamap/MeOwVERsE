# 999002 用語索引

| 用語 | 一行の意味と解説先 |
|---|---|
| SDK / runtime | 作る道具／実行する土台。[前提環境](001000_Maintenance_インストール_前提環境.md) |
| RID | OS と CPU の組合せを示す配布識別子。[前提環境](001000_Maintenance_インストール_前提環境.md) |
| self-contained | runtime を同梱する配布方式。[配置](001001_Maintenance_インストール_配置の決め方.md) |
| dotnet tool | NuGet パッケージから kk CLI 単体を導入する副経路。[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| installation DB / registry | 初期化と保存先の台帳を管理する本体の登録簿 DB。対象は root marker から解決。[配置](001001_Maintenance_インストール_配置の決め方.md) |
| datastore / project DB | 案件ごとの保存領域／そこにある project.db。[バックアップ](003000_Maintenance_バックアップと復旧_datastoreとMewMew.md) |
| workspace | コマンドが対象にする案件の作業ルート。[共通指定](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| MewMew | 指示・報告・Archive 等の現物を置く場所。[配置](001001_Maintenance_インストール_配置の決め方.md) |
| schema / migration | DB の構造／構造を次の版へ進める処理。[移行](002000_Maintenance_バージョンアップと移行_スキーマ移行の考え方.md) |
| transaction | 一連の DB 更新をまとめて確定または取消する単位。[移行](002000_Maintenance_バージョンアップと移行_スキーマ移行の考え方.md) |
| WAL | SQLite の本体ファイルとは別に更新を保持するログ。[バックアップ](003000_Maintenance_バックアップと復旧_datastoreとMewMew.md) |
| ContextFiles / 世代 | DB から作る6つの文脈ファイル／同時に公開する一組。[整理](004001_Maintenance_日常保守_データの整理.md) |
| GC / trash | 不要な旧世代の明示整理／削除前に名前を変えた退避領域。[整理](004001_Maintenance_日常保守_データの整理.md) |
| symlink | 別のファイルやディレクトリを指すリンク。[整理](004001_Maintenance_日常保守_データの整理.md) |
| archive preserve / restore | 原 ZIP の検証・DB 保全／保全済み原バイトの明示復元。[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| manifest / BLOB | ZIP の内容目録／DB 内に保存するバイナリの原バイト。[バックアップ](003000_Maintenance_バックアップと復旧_datastoreとMewMew.md) |
| document capture | MewMew 相対 ref の現物を文書版として採取する操作。[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| trust anchor / prefix | DB 外に残す履歴の指紋／履歴の先頭の確定区間。[アンカー](003001_Maintenance_バックアップと復旧_アンカーの扱い.md) |
| projection / high-water | アンカー head を Git 側へ写した JSON／ローカルで記録する到達最大世代。[アンカー](003001_Maintenance_バックアップと復旧_アンカーの扱い.md) |
| snapshot / watermark | 閲覧用 JSON／イベントの到達位置。[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| outbox | 成功した CLI のイベント更新後に snapshot を書く指定先。[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md) |
| intent / writer | 実行前に残す意思の記録／DB へ書込むプログラム。[診断](004000_Maintenance_日常保守_doctorの読み方と対処.md) |
| memory rollup / SupersededBy | 元の記憶を消さず抜粋に束ねる操作／元から要約への参照。[整理](004001_Maintenance_日常保守_データの整理.md) |
| MCP / Actor | 接続ツールの呼出し口／記録上の実行主体。[整理](004001_Maintenance_日常保守_データの整理.md)・[役割の境界](999001_Maintenance_Appendix_他の肩書きとの関連.md) |
| verdict / accept | 監査判定／人間 boss の最終受理。[他の肩書き](999001_Maintenance_Appendix_他の肩書きとの関連.md) |
| downgrade / rollback | 道具・構造を旧版へ戻すこと／本 CLI では開発マイルストーンの補償操作。[戻し方](002002_Maintenance_バージョンアップと移行_戻し方.md) |
