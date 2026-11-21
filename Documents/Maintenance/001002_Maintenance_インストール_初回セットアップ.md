# 001002 初回セットアップ

最初に `~/.local/bin/kk`（Windows は `kk.cmd`）と `~/.local/lib/meowverse/` の CLI 本体、Git を確認します。installation DB の既定は `~/.local/share/meowverse/installation.db` です。導入用 workspace、MewMew の絶対パスを決め、bootstrap に渡す DB の親を `mkdir -p "$HOME/.local/share/meowverse"` で事前に作ります。別配置なら `--registry-db /absolute/path/to/installation.db` を各コマンドで指定します。空の Actor 登録簿には boss がまだいないため、通常の `actor register` だけで最初の boss を作る手順にはなりません。

1. [配布スキルパックの空環境準備](../../distribution/skill-pack-v1/README.md)の `bootstrap.json` を保存し、全パスを実値へ置換します。既定配置では JSON の `db` に `$HOME/.local/share/meowverse/installation.db` を展開した絶対パスを記します（JSON 内で `$HOME` は展開されません）。これは人間の導入操作です。ソース版なら、同 README の `MEOWVERSE_SOURCE` を設定して次を実行します。

   ```sh
   dotnet run --project "$MEOWVERSE_SOURCE/distribution/skill-pack-v1/host/MeOwVERsE.SkillPack.csproj" -- bootstrap.json
   ```

   成功 JSON と終了0を確認します。human boss、Active で top-level タグのある manual auditor、manual operator が作られます。初期登録用の excluded な gemini / claude-code のみがある状態は許容されますが、既設登録簿への再実行は拒否されます。拒否時に DB を消さず、対象が空環境か、登録済みの Actor を使うべきか確認します。配布バイナリなら同じ JSON を配置済み SkillPack 実行ファイルへ渡せます。

2. [plan の完全な例](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md)を基に、名前、目的、絶対 LocalPath、remote、host_kind、本体 framework の URL と固定 ref、ブランチ戦略、datastore、prefix を boss と確定します。新規 LocalPath は未存在である必要があります。認証情報は plan に書きません。

   ```sh
   kk --actor boss --json project init --plan /absolute/path/to/plan.json
   ```

   `initialization.id`、`step=remote`、`presentation.event_id` を保存します。このコマンドは最初の提示までで、まだ remote 作成や clone を実行しません。

3. 提示を人間が読み、各段について次の承認と再開を順番に実行します。ID は直近の返却値を使います。

   ```sh
   kk --actor boss --json project approve PRESENTATION-ID --result '配置とこの段の実行内容を確認した理由' --decision approve
   kk --actor boss --json project init --resume INITIALIZATION-ID
   ```

   | 段 | 保守担当が確認するもの |
   |---|---|
   | Remote | remote の作成先と権限。既存取り込みなら remote の存在検証 |
   | Clone | LocalPath の配置と origin。既存取り込みでは既存履歴と origin の保持 |
   | Submodule | 本体の URL と固定 ref、`MeOwVERsE/` への配置 |
   | Datastore | plan の保存先に `project.db`、boss とブランチ戦略の登録 |
   | MewMew | Instructions・Reports・Archive 等、project-plan と文脈ファイルの生成 |
   | Branches | 利用者の変更を壊さない検査、初期化ファイルの commit、必要な main／develop、develop への切替 |

   各承認は1段だけに有効です。失敗時は `project show INITIALIZATION-ID` で保存状態と実ファイル・認証・Git のログを照合し、同じ ID から再開します。未承認や reject の段は進みません。Branches で利用者の未追跡ファイル等が検出されたら、勝手に消さず所有者と整理します。

4. 最終出力が `step=complete`、`presentation=null` になったら、自動作成された root marker と登録簿の完成案件を確認します。

   ```sh
   kk --actor boss --json project list
   cat /absolute/path/to/project/.meowverse/project.json
   cd /absolute/path/to/project
   ```

   list の完成案件の `project_id` と marker の ID、datastore を照合します。以後は案件の root またはその配下で実行し、marker と登録簿から project DB を解決します。既存登録案件に marker がなければ、`kk --actor boss project mark --project-id PROJECT-ID --root /absolute/path/to/project` で作成します。`project switch` は legacy・情報用で、対象の選択には使いません。初期化が引き継ぐ利用者 Actor は boss だけなので、auditor・operator・worker は project DB 側にも登録・確認します。登録の引数は[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)を参照してください。

5. 初回診断は対象パスを明示して実行します。

   ```sh
   kk --db /absolute/path/to/project/datastore/project.db --workspace /absolute/path/to/project --mew-mew /absolute/path/to/project/MewMew --actor boss --json doctor
   ```

   診断の終了0と JSON の各 `severity / code / subject / evidence` を確認します。6文脈が同じ最新 stamp（生成元イベントを示す印）で読めること、登録先・参照先の食い違いがないこと、未確定実行がないことが初期状態の目安です。空のチケット一覧は正常です。未導入アンカーの `anchor-unconfigured` や、参照にない project-plan 等の `orphan-document` は内容を確認して扱い、機械的に「所見0件」を目指して消しません。[日常診断](004000_Maintenance_日常保守_doctorの読み方と対処.md)で読み分けます。

既存案件では開始コマンドに `--existing` を加えます。LocalPath は `.git` のある checkout で、origin と plan の remote が等価でなければなりません。この経路は remote 作成・clone・push を行いません。初期化済みの DB に bootstrap を再実行せず、[Administrator の導入](../Administrator/002000_Administrator_プロジェクトのライフサイクル_導入とウィザード.md)と調整します。

根拠: [CLI](../../src/Cli/Program.cs)、[ProjectService](../../src/KittenKitten/Core/Application/ProjectService.cs)、[ProjectWorkspace](../../src/Cli/Infrastructure/ProjectWorkspace.cs)、[初期化手順](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md)、[運用手順](../../docs/operations.md)。
