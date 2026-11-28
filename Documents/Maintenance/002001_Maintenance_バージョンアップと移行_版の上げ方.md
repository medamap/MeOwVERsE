# 002001 版の上げ方

更新は、道具一式の置換と、使っている各 DB の初回接続を一組として行います。`kk version` が変わっただけでは全案件の移行確認は済みません。現 CLI は `0.1.0` を返すため、その表示だけで異なるコミットを識別できるとも限りません。

1. 対象版の説明・移行上の注意、配布 checksum またはソースのコミット、現在の導入方式を記録します。保守時間を Operator と決め、worker、Host、MCP／JSON アダプター、旧版 CLI など対象 DB への書込みを止めます。未確定の実行があれば先に調査し、新旧 writer を混在させません。
2. installation DB と全 project DB のパス、対応する workspace・MewMew・アンカーを一覧にします。旧 payload／旧ソースの固定 ref と、[同じ時点の整合バックアップ](003000_Maintenance_バックアップと復旧_datastoreとMewMew.md)を別領域へ保管します。snapshot JSON だけで代用しません。
3. zip 方式では checksum を照合し、新しいパッケージのインストーラを[導入時と同じ手順](001001_Maintenance_インストール_配置の決め方.md)で実行します。`~/.local/lib/meowverse/` 全体が置換され、旧 `~/.local/bin/meowverse/` は除去されるので DLL・native library を旧版から継ぎ足しません。ソースから作る場合は承認済み対象 ref の checkout で `./build.sh` を実行し、配布物を導入します。開発ツリーを本番用コピーにはしません。dotnet tool 方式は[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)のローカルフィード再導入を使います。
4. `kk version` と `kk --help` を実行し、想定した実体が起動することを確認します。ソースでは `git rev-parse HEAD`、配布物では受領した checksum も版の記録に添えます。失敗なら PATH、同名のシェル関数、RID、runtime を確認し、DB の移行へ進みません。
5. バックアップ済みの installation DB について、登録済みの実際の Actor で次を実行します。

   ```sh
   kk --registry-db /absolute/path/to/installation.db --actor boss --json project list
   ```

   通常接続により必要な移行が走り、案件一覧が読めることを確認します。これは純粋な移行専用コマンドではなく、通常起動の処理も通ります。自動探索による補完を避けるため、実際の導入用 workspace／MewMew も必要に応じて共通オプションで明示します。
6. **各 project DB** を順に、次の通常接続で初めて開きます。

   ```sh
   kk --db /absolute/path/to/project/datastore/project.db --workspace /absolute/path/to/project --mew-mew /absolute/path/to/project/MewMew --actor boss --json list
   kk --db /absolute/path/to/project/datastore/project.db --workspace /absolute/path/to/project --mew-mew /absolute/path/to/project/MewMew --actor boss --json doctor
   ```

   一覧が読め、診断結果を更新前と照合できることを確認します。`list` も通常起動に伴う移行・文脈生成等を通るため、バックアップ後に行います。doctor 自体は移行しません。診断が成功しても所見を必ず読み、旧版の実行制御情報、文書・ZIP・アンカーの不一致は[診断節](004000_Maintenance_日常保守_doctorの読み方と対処.md)で扱います。
7. schema v21（0021）は `meta.selection_model=root-identity-v21` を記録します。案件ごとに `.meowverse/project.json` の ID を登録簿と照合し、既存案件に marker がなければ `kk --actor boss project mark --project-id PROJECT-ID --root /absolute/path/to/project` で作成します（登録簿が別配置なら `--registry-db` も指定）。対象解決は明示 DB → root marker → `--project <id>` と登録簿の順で、`project switch` の選択履歴は対象に使いません。
8. 案件ごとに接続結果・所見・未確認事項を記録し、Operator と再開対象を確認します。失敗した案件はその状態を保全して止め、他案件で成功したことを理由に強制的に進めません。移行の注意書きが不明なら監査者に確認します。

根拠: [README](../../README.md)、[build.sh](../../build.sh)、[CLI](../../src/Cli/Program.cs)、[DB 移行](../../src/KittenKitten/Core/Infrastructure/SqliteTicketingDatabase.cs)、[運用手順の更新前停止](../../docs/operations.md)。
