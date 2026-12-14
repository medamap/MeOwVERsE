# MeOwVERsE / ミューバース

[English README](README_en.md) | [トップ監査AI向け文書](docs/FOR_TOP_AUDITOR.md)

AI エージェントの開発作業を、指示→実行→証拠付きレポート→監査→人間の受理として記録する、ローカルのチケットシステムです。C# / .NET 10、SQLite を使用します。

- **KittenKitten**: チケット、実行セッション、検証、署名付き判定を管理します。
- **MewMew / ZipDeKure**: 指示・報告・イベントと、manifest／ハッシュ付き成果物アーカイブを保持します。
- **Nyajesty**: localhost 専用の運用 Web UI（ボード、相談、handoff、Doctor）です。
- 外部セッション本体と実行試行を分けて記録し、起動前 intent とプロジェクトロックで重複起動を防ぎます。不確定な実行は明示復旧で扱います。
- 保全済み ZIP と採取済み参照文書は DB から原バイトで復元できます。ローカル信頼アンカーの発行・診断と ContextFiles 世代の明示 GC を提供します（schema 0019 で導入。現行スキーマは 27）。
- spawn／resume の受理時点で、チケット専用の staging 領域 `MewMew/Staging/<ticket>/` を用意してワーカーの許可範囲に含め、環境変数 `KK_STAGING_DIR` などで提示します。

boss（人間）→ auditor（最終監査）→ operator（実行管理）→ worker の役割で運用します。監査 accept と最終受理は別操作です。判定の署名は Actor・モデル・セッション・時刻への帰属とハッシュ連鎖であり、ログイン認証ではありません。

## 全体像： 層構造とコンポーネント

MeOwVERsE は、人間と複数の AI エージェントが役割を分担して開発を進めるための仕組みです。層は上から「方針 → 監査 → 仲介 → 実行管理 → 台帳 → 実装」と並びます。

```
[ BOSS ] 人間です。方針を決めてトップ監査AIに指示を出し、最後に受理します
　↓
<< CAT-WALK >> トップ監査キューを内蔵する仲介 Web サービス（将来形。現在はチャット窓がこの通り道です）
　↓
[ トップ監査AI ] 最高責任者AIです。BOSS の指示をもとにマイルストンとチケットを決め、オペレータに登録させ、最終監査を行います
　↓
<< MotherCat >> 指示書とオペレータ用プロンプトを決定論的に合成し、監査者とオペレータを橋渡しします（設計済み）
　↓
[ オペレータAI ] チケットの登録、ワーカーの起動（spawn）、見守り、一次確認を行います
　↓
<< KittenKitten >> チケット台帳の中核です。状態遷移、証拠（claims）の検証、判定（verdict）を担います
　↓
[ ワーカーAI ] 指示書どおりに実装し、証拠付きレポートで報告します
```

### 各ロールの説明

- **BOSS（人間）**: 方針の決定者です。トップ監査AIへ指示を出し、監査を通過した成果物を最終的に受理（accept）します。accept は boss だけの操作です。
- **トップ監査AI**: 最高責任者AIです。BOSS の指示をもとにマイルストンとチケットを設計し、オペレータに登録させます。ワーカーの成果物はレポートの文面でなく実物（差分とテスト結果）で監査し、判定（verdict）を出します。割り当てられたAIがこの役割を担うための実務文書が [トップ監査AI向け文書](docs/FOR_TOP_AUDITOR.md) です。
- **オペレータAI**: 実行管理者です。チケットの登録と ready 化、ワーカーの spawn、進捗の見守り、一次確認（review）を行います。
- **ワーカーAI**: 実装者です。指示書どおりに作業し、変更の証拠（claims）を添えて report します。

### コンポーネントの関係

```
BOSS（人間） ──指示・受理── トップ監査AI ──登録依頼・指示書── オペレータAI
                                                              │ kk CLI
                                                              ▼
ワーカーAI ──spawn / report── KittenKitten（台帳）── MewMew（管理データ）
                                 │
                                 ├── Nyajesty（人間向け Web UI、localhost）
                                 └── ZipDeKure（成果物アーカイブ）

将来形: MotherCat が CAT-WALK（監査キュー）と CAT-TOWER（KittenKitten の Web 窓口）の
        両方を監視し、監査の「登り」と指示・判断の「降り」を仲介します
```

- **KittenKitten（kk）**: チケット、実行セッション、検証、署名付き判定を管理する中核です。CLI は `kk`。実装済み・運用中です。
- **MewMew**: 各プロジェクトの管理データ置き場（フォルダ）です。指示書、staging 領域、レポート、文脈ファイル（ContextFiles）の世代などを保持します。
- **Nyajesty**: localhost 専用の人間向け運用 Web UI（ボード、相談、handoff、Doctor）です。実装済みです。
- **ZipDeKure**: 成果物を manifest／ハッシュ付きで保全・復元するアーカイブ部品です。
- **MotherCat（mc）**: 監査者の意図（委任の範囲、絶対条件、手順）を、指示書とオペレータ用プロンプトへ決定論的に合成する生成器です。対象プロジェクトの DB は読み取り専用でのみ開きます。設計済みで、実装はマイルストン MC-M1 から進めます。
- **CAT-TOWER**: KittenKitten の Web 窓口（ロードマップ）です。REST でチケットの登録・更新・参照を行い、ユーザー認証が必須で、進捗ビューアーを内蔵します。
- **CAT-WALK**: トップ監査キューを内蔵し、トップ監査とオペレータを仲介する Web サービス（ロードマップ、二段タワー構成の片翼）です。トップ監査側の接続コマンドは **CatButler** です。

現在の標準運用は、BOSS → トップ監査AI → オペレータAI → ワーカーAI をチャット窓と kk CLI で回す形です。CAT-WALK／CAT-TOWER／MotherCat の常駐形は将来形であり、未実装のものを実装済みとは書きません。

## 導入

### Releases のバイナリ

配布は GitHub public ミラーの [Releases](https://github.com/medamap/MeOwVERsE/releases) で行います。OS・CPU に合うアーカイブと `SHA256SUMS` を取得し、照合して専用ディレクトリへ展開します。DLL・native library を含むフォルダ全体を保持してください。self-contained 版は .NET runtime の別途導入が不要です。Git と、利用する worker CLI／API の認証は別途必要です。最短の導入手順は [クイックインストール](docs/guide/quick-install.md) にあります。

配布 zip は `cli/`、`host/`、`skill-pack/` と文書、`install.sh` / `install.ps1` を含みます。macOS/Linux では checksum を照合して展開したディレクトリで実行します（例は Apple Silicon）:

```sh
shasum -a 256 -c MeOwVERsE-osx-arm64.zip.sha256
unzip MeOwVERsE-osx-arm64.zip
sh MeOwVERsE-osx-arm64/install.sh
export PATH="$HOME/.local/bin:$PATH"
kk version
kk --help
```

Windows x64 では `Get-FileHash -Algorithm SHA256` の結果を `.zip.sha256` と照合し、`Expand-Archive` で展開後、同梱の `install.ps1` を PowerShell で実行します。`$HOME\.local\bin` を PATH に追加すると `kk`（`kk.cmd`）を使えます。

導入先は `~/.local/bin/kk`（Windows は `kk.cmd`）と `~/.local/lib/meowverse/` です。再導入時にはこのアプリ専用フォルダを置き換えます。Host は `~/.local/lib/meowverse/host/MeOwVERsE.Host`、JSON アダプターは `~/.local/lib/meowverse/skill-pack/MeOwVERsE.SkillPack` を呼びます（Windows は `.exe`）。DLL・native library を含む各フォルダ全体を保持してください。インストーラは PATH を自動変更しません。旧 bin 配下の payload は再導入時に除去します。開発ツリーを本番用コピーとして使わず、承認した配布物を導入します。

登録簿の既定は `~/.local/share/meowverse/installation.db` です（`--registry-db`、次いで `MEOWVERSE_REGISTRY_DB` が優先）。各 project root の `.meowverse/project.json` が案件の identity です。通常操作の対象は明示 `--db` / `MEOWVERSE_DB` → 最寄りの root marker → `--project <id>` と登録簿の順で解決し、対象が決まらなければ案内エラーになります。登録簿なしでは旧 `.mewmew/project.db` 探索の互換経路も残ります。初期化完了時に marker が自動作成され、既存登録案件は `kk --actor boss project mark --project-id PROJECT-ID --root /absolute/project-root` で作成できます。`project switch` は最後に切り替えた ID を記録する legacy・情報用操作で、操作対象を変更しません。

### ソースから（build.sh）

.NET 10 SDK、Git、初回 restore 用の NuGet 接続が必要です。本リポジトリを展開して実行します（bash/zsh 等）。

```sh
export MEOWVERSE_SOURCE=/absolute/path/to/MeOwVERsE
cd "$MEOWVERSE_SOURCE"
./build.sh --build-only
dotnet test
kk() { dotnet "$MEOWVERSE_SOURCE/src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll" "$@"; }
kk version
kk --help
```

`./build.sh --build-only` は従来の Release ビルドです。追加引数を `dotnet build` に渡します。

配布物は `./build.sh` 一本で生成します。.NET 10 SDK、Git、`tar`、`zip`、`shasum`、NuGet 接続が必要です。任意の cwd から実行でき、`artifacts/releases/` に `MeOwVERsE-<RID>.zip`、各 `.zip.sha256`、`SHA256SUMS` を出力します。対象 RID は `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64` / `linux-arm64` です。CLI・Host・SkillPack を各 RID で self-contained publish し、文書は HEAD の追跡済み `docs/`・`distribution/`、README・LICENSE は作業ツリーから収録します。生成成功時に前回の `artifacts/releases/` を置き換えます。公開用には承認済みの clean な checkout を使ってください。全 RID の生成成功と各 OS での動作確認は別です。

生成処理はローカルまでです。署名・OS パッケージ・公開は行いません。[初回公開手順](docs/releasing.md)の手動 publish・tar 作成部分は、この zip と checksum の生成で代替できます。GitHub 認証・タグ・draft Release の確認・公開は同手順に従って別途行います。

### dotnet tool（ローカルフィード・副チャネル）

ADD-02 のビルド済みバイナリを主な配布方法とし、kk CLI 単体は NuGet の dotnet tool としても生成できます。この方法には .NET 10 SDK と .NET 10 runtime が必要です。nuget.org には未公開です。リポジトリのルートで実行します。

```sh
dotnet pack src/Cli/MeOwVERsE.Cli.csproj --configuration Release
dotnet tool install MeOwVERsE.Cli --version 0.1.0 \
  --source "$PWD/artifacts/nuget" --tool-path "$PWD/artifacts/kk-tool"
./artifacts/kk-tool/kk version
./artifacts/kk-tool/kk --help
```

生成先は `artifacts/nuget/MeOwVERsE.Cli.0.1.0.nupkg`、コマンド名は `kk` です。`--source` でローカルフィードのみを指定し、`--tool-path` でグローバル導入や既存の `kk` と分離します。再導入時は `dotnet tool uninstall MeOwVERsE.Cli --tool-path "$PWD/artifacts/kk-tool"` を実行してから上記を再実行します。任意の cwd から使うには導入先の絶対パスを PATH に追加します。Host・SkillPack・配布文書は ADD-02 の zip を使用してください。ここで行うのはローカル生成・導入までで、nuget.org への公開は boss の判断と別途の手続きが必要です。

Homebrew など標準外の場所に .NET を導入していて `kk` が runtime を検出できない場合は、`dotnet --info` で実際の導入先を確認し、`dotnet` 実体と `shared/` のあるディレクトリを `DOTNET_ROOT` に設定します。Homebrew の例は `export DOTNET_ROOT="$(brew --prefix dotnet)/libexec"` です。

## 最小の使い方

1. **初期化**: [空環境の Actor 登録](distribution/skill-pack-v1/README.md) と [プロジェクト初期化の全手順・plan.json](distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md) に従います。`project init --plan` は提示までで、各段の boss 判断と `project approve` → `project init --resume` が必要です。完了後は `<project-root>/<datastore>/project.db` を使います。installation DB と混同しないでください。
2. **チケット**: 対象 DB の Active Actor、実在する指示書、登録・probe 済み worker を用意して登録します。Actor の登録には boss の `actor register`、worker のプローブには `probe <actor>`（`actor probe` と同じ）を使います。初期化はプロジェクト DB に boss のみ引き継ぐため、auditor・operator・worker はプロジェクト側にも登録が必要です。CLI/API worker は登録時に Disabled となり、認証成功の probe で Active になります。
3. **実行と監査**: operator が ready、worker が spawn、証拠を添えて report、担当が review、auditor が最終判定、boss が accept します。以下は配置済みプロジェクト用の例です。ID・パス・モデル・セッションは実値に置き換え、各段の成功を確認して進みます。

```sh
export MEOWVERSE_DB=/absolute/path/to/project/datastore/project.db
export MEOWVERSE_WORKSPACE=/absolute/path/to/project
export MEOWVERSE_MEW_MEW="$MEOWVERSE_WORKSPACE/MewMew"
kk --actor operator --json register --title '変更の目的' --instruction Instructions/task.md --assignee worker
# 返った id を以下の KKT-0001 の代わりに使う
kk --actor operator ready KKT-0001
kk --actor worker spawn KKT-0001 --model actual-probed-model --prompt '承認された指示全文'
# 作業・証拠・レポートの作成後
kk --actor worker report KKT-0001 --file /absolute/path/to/report.md --claims /absolute/path/to/claims.json
kk --actor operator review KKT-0001 --model actual-review-model --session actual-review-session --reason '実際の検証根拠'
```

`Instructions/task.md` は MewMew 相対の指示書参照です。最終監査は [スキルパックの JSON アダプター](distribution/skill-pack-v1/README.md) の `submit_verdict` を auditor で呼び出します（`decision=accept`、実際の根拠・model・session を指定）。登録成功後も状態は `in_review` です。人間 boss が結果を確認して実行します。

```sh
kk --actor boss accept KKT-0001 --reason '監査結果と成果物を確認した受理理由'
kk --actor operator --json show KKT-0001
kk --actor operator --json doctor
```

空の claims は証拠照合済みという意味ではありません。worker の登録・adapter の前提、差し戻し、手動操作、handoff は [運用手順](docs/operations.md) を参照してください。

## コマンド一覧

現 CLI（2026-12-05、v1.1.2）の一覧です。`kk <command> --help` で引数を確認します。全般に `--db` / `--actor` / `--workspace` / `--mew-mew` / `--json` を併用できます。登録と通常運用の DB、installation registry の `--registry-db` を区別してください。

| 用途 | コマンド／サブコマンド |
|---|---|
| チケット | `register`, `register-batch`, `relation add`, `relation remove`, `list`, `show`, `assign`, `ready`, `hold`, `unhold`, `cancel`, `transition`, `force-grant`, `force` |
| 担当者・参加者 | `actor register`, `actor list`, `actor probe`, `probe <actor>`, `participant` |
| 進捗・スナップショット | `progress <ticket> <percent> <note>`, `snapshot`（ビューアー用 JSON の書き出し） |
| 指示パッケージ | `prompt <ticket>` |
| 実行・監査 | `spawn`, `resume`, `interrupt`, `report`, `review`, `verdict`, `accept` |
| 実行復旧 | `execution show`, `execution reconcile`, `execution resolve`, `execution resolve-legacy` |
| アーカイブ | `archive <ticket> --action <token> --files <paths...>`, `archive preserve`, `archive restore` |
| 文書版 | `document capture`, `document versions`, `document restore` |
| 文脈・交代 | `context`, `context gc`, `handoff`, `handoff-confirm`, `handoff-status` |
| 信頼アンカー・診断 | `anchor init`, `anchor checkpoint`, `doctor` |
| プロジェクト | `project init`, `project resume`, `project show`, `project present`, `project approve`, `project list`, `project mark`, `project switch`（legacy・情報用） |
| 開発マイルストン | `milestone strategy`, `milestone create`, `milestone list`, `milestone close`, `milestone note <id> <note>`, `milestone assign`, `milestone tickets` |
| 節目 | `wizard list`, `wizard show`, `wizard complete`, `wizard prepare-delivery`, `wizard template`, `wizard set-template` |
| 委任・補償 | `delegation grant`, `delegation list`, `delegation revoke`, `rollback` |
| VCS | `vcs branch`, `vcs list`, `vcs approve`, `vcs push`, `vcs create`, `vcs status`, `vcs merge` |
| 情報 | `version`, `--help` |

復元・復旧・GC・アンカーの前提と例は [運用手順](docs/operations.md) を参照してください。アーカイブ構築は明示操作です。アンカー第1段はローカルの確定履歴との照合で、独立保管や復旧用バックアップを提供しません。API worker は契約と unsupported スタブまでです。`probe <actor>` は `actor probe` と同じ boss 専用のプローブ・登録簿更新を行います。`prompt <ticket>` は Active Actor が指示書・requires_info 成果物・関連文脈を単一コードブロックで取得し、`--json` では同じ本文を `text` に返します。両コマンドはチケットの状態・イベントを変更しません。

## ガイド

使う側のための案内は [MeOwVERsE ガイド](docs/guide/README.md) にあります。

- [概要と本質](docs/guide/overview.md): AI エージェントにそれぞれロールプレイさせながら、ひとつのプロダクトを完成させる。人間が面倒を見なければいけないところを AI エージェントが補ってくれる。しかし、人間側から必要な情報を全て提示しなければいけない。
- [構成](docs/guide/architecture.md) / [KittenKitten](docs/guide/kittenkitten.md) / [MotherCat](docs/guide/mothercat.md) / [MewMew](docs/guide/mewmew.md) / [Meow（鳴き声）](docs/guide/meow.md)
- [マイルストン管理](docs/guide/milestones.md) / [チケット管理](docs/guide/tickets.md) / [進捗ビューワー](docs/guide/progress-viewer.md) / [役割（ロール）](docs/guide/roles.md)
- [クイックインストール](docs/guide/quick-install.md) / [ハウトゥユーズ](docs/guide/how-to-use.md)

## ドキュメントと開発

- [トップ監査AI向け文書](docs/FOR_TOP_AUDITOR.md): トップ監査AIに割り当てられたAIエージェントのための実務文書
- [ドキュメント索引](docs/README.md): 設計 MV1〜MV9 と運用資料
- [運用手順](docs/operations.md): 監査、引き継ぎ、委任、ロールバック、Doctor
- [スキルパック v1](distribution/skill-pack-v1/README.md): 導入用 JSON アダプターと役割別の開始手順
- [ミラー開設・初回リリース](docs/releasing.md): boss 認証後に実施する手動作業

GitLab（poppo-farm/MeOwVERsE、private）が正本、GitHub は public の一方向ミラーとする方針です。既定ブランチ戦略は `main` → `develop` → `milestone/<id>` → `ticket/<ticket-id>`。設計 MV1〜MV9 はフィックス済み、実装は DM1〜DM6 を完了し、実プロジェクトで運用中です。ライセンスは [MIT](LICENSE)。
