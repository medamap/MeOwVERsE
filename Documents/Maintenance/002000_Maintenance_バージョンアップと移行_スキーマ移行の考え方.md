# 002000 スキーマ移行の考え方

スキーマは DB の表・列・制約の構造です。CLI の製品版 `0.1.0` と、DB の `meta` に記録する `schema_version` は別の番号です。このブランチではチケット DB の移行配列が `0021` まであり、0020 で開発マイルストーンの所感本文・時刻・Actor の3列を追加し、0021 で `selection_model` を記録します。README や設計 MV4 の `0019` までの索引は以前の照合点なので、更新時には実装と対象版を見ます。

通常の書込み可能な DB 接続を初めて開く際、不足する migration（構造変更処理）が順に自動適用されます。`meta` の `migration:NNNN` に実行時刻、`schema_version` に到達版を記録し、外部キー（別の表との参照）の検査を含めて一括 commit します。途中失敗は transaction の rollback となります。負の版や実装より新しい版は受け入れません。

「起動時」はすべてのコマンドが必ず移行するという意味ではありません。`version` と help は案件の準備前でも使え、CLI `doctor`・`snapshot`・`anchor init/checkpoint` は通常起動を避ける読取経路です。doctor で旧 DB を見ただけでは更新は終わりません。installation DB にも共有のチケット基盤が使われますが、`projects / project_initializations / project_selection` は別の登録簿ストアが作成する表で、架空の追加 migration 番号を割り当てません。

移行前の自動バックアップ機能や自動 downgrade（旧構造へ戻す処理）は提供されていません。transaction は途中失敗への防御であり、更新後に記録した仕事を旧版へ戻す資料ではありません。旧 writer（書込むプログラム）と worker を止め、[整合バックアップ](003000_Maintenance_バックアップと復旧_datastoreとMewMew.md)を取り、復元を試す運用が必要です。

失敗した場合は、新版の実行ファイル・コミット、DB のパス、エラー本文、発生時刻、停止前後の状態を保存します。`Unsupported ticketing schema version` は対象 DB がその実装の受入範囲外、`Migration would leave invalid foreign keys` は移行後の参照検査が不成立という意味です。パス・権限・ロック・空き容量・取り違えも調べます。`meta` の版を手で下げたり、列や履歴を直して通したりせず、元のバックアップと失敗した現物を監査者へ渡します。

schema v21（0021）は `meta.selection_model=root-identity-v21` を記録します。`project_selection` の最後の switch 履歴は legacy・情報用で、対象解決には使いません。各案件の `.meowverse/project.json` を確認し、既存登録案件への作成は `project mark` を使います。

根拠: [SqliteTicketingDatabase](../../src/KittenKitten/Core/Infrastructure/SqliteTicketingDatabase.cs)、[CLI の起動分岐](../../src/Cli/Program.cs)、[設計 MV4 の移行索引](../../docs/MeOwVERsE_MV4_データ設計.md)、[登録簿ストア](../../src/KittenKitten/Core/Infrastructure/SqliteProjectStore.cs)。
