# 999000 保守向けコマンド・オプション詳細

以下は実装とビルド済み CLI の help に照合した保守用の説明です。例のパス、Actor、ID は実値へ置換します。help は `kk COMMAND --help` で案件の準備前にも読めます。製品情報は `kk version` を使います。help に表示される共通フレームワークの `--version` と混同しません。

## 共通指定と対象の選択

通常のプロジェクト操作は、次の環境変数を設定したシェルで実行できます。

```sh
export MEOWVERSE_DB=/absolute/path/to/project/datastore/project.db
export MEOWVERSE_WORKSPACE=/absolute/path/to/project
export MEOWVERSE_MEW_MEW=/absolute/path/to/project/MewMew
kk --actor auditor --json doctor
```

同じ意味の `--db /... --workspace /... --mew-mew /...` を毎回明示しても構いません。初期化や登録簿操作へ進むときは、プロジェクト用の環境変数を混ぜない専用シェルを使うか、対象に合わせて各パスを明示します。

- `--db <path>` は対象 DB です。明示オプション、次いで `MEOWVERSE_DB` が優先します。未指定なら最寄りの root marker `.meowverse/project.json` の project_id を登録簿で解決し、marker がなければ `--project <id>` を登録簿で解決します。対象が決まらなければ案内エラーです。空の別 DB を作らないよう、実在と用途を先に確認します。
- `--project <id>` はグローバルオプションです。案件外から ID を指定して登録簿の datastore・LocalPath・MewMew を使えます。明示 DB と root marker が優先するため、別案件の root 内では切替手段にしません。
- `--registry-db <path>` は installation DB です。明示した絶対パス → `MEOWVERSE_REGISTRY_DB` → 既定 `~/.local/share/meowverse/installation.db` の順です。`project init/list/show/present/approve/resume/abandon/mark/switch` は root marker より先に登録簿を使いますが、明示 `--db` / `MEOWVERSE_DB` は引き続き優先します。`project wind/language/outbox` と通常操作・snapshot は案件側です。登録簿は directory・台帳であり、`project_selection` を対象決定に使いません。
- `--workspace <dir>` は作業ルートです。明示値、`MEOWVERSE_WORKSPACE`、marker の root または `--project` の LocalPath、旧探索、最後に cwd の順で不足値を補います。
- `--mew-mew <dir>` は文書ルートです。明示値、`MEOWVERSE_MEW_MEW` が優先し、marker／`--project`／旧探索なら root 配下の `MewMew/`、それでもなければ workspace 配下の `.mewmew` です。相対パスは workspace 基準です。anchor projection は独立した固定 `MewMew/anchor-projection.json` です。
- marker 探索は cwd から祖先へ進み、最寄りの `.meowverse/project.json` を読みます。不正 marker や不明 ID はエラーです。互換経路として登録簿なしでは旧 `.mewmew` ディレクトリの探索で `.mewmew/project.db` を補います。明示 DB でも不足 workspace・MewMew の旧探索は残ります。任意の datastore 名を探す機能ではありません。
- `--actor` は記録上の実行主体の ID です。通常操作では必須で、登録済み Active な非 system Actor を使います。`version`・help・snapshot は準備前にも使えます。環境変数での Actor 省略経路は CLI にありません。boss と名乗る指定は承認権限を与える仕組みではありません。
- `--json` は既定で無効、付けると機械向けの snake_case JSON を返します。doctor の終了0でも所見はあり得ます。通常出力でも JSON を使うコマンドがあります。失敗では終了コードとエラー本文も保存します。
- `--git-cli / --github-cli / --gitlab-cli` の既定は `git / gh / glab`。ウィザード等で実行する Git・ホスト CLI の実体を差し替える場合に使います。パス指定で認証や操作承認は代替できません。

## 空環境の導入とプロジェクト初期化

最初の boss は本体の通常 `actor register` では作れません。[初回セットアップ](001002_Maintenance_インストール_初回セットアップ.md)にある SkillPack の `bootstrap` JSON を使います。`operation, db, workspace, mew_mew, actor` はすべて必須です。DB 親は既存ディレクトリとし、空の登録簿だけに実行します。再実行で既設 DB を更新する用途ではありません。

```sh
kk --registry-db /absolute/path/to/installation.db --actor boss --json project init --plan /absolute/path/to/plan.json
kk --registry-db /absolute/path/to/installation.db --actor boss --json project show INITIALIZATION-ID
kk --registry-db /absolute/path/to/installation.db --actor boss --json project present INITIALIZATION-ID
kk --registry-db /absolute/path/to/installation.db --actor boss --json project approve PRESENTATION-ID --result 'この段を確認した実際の理由' --decision approve
kk --registry-db /absolute/path/to/installation.db --actor boss --json project init --resume INITIALIZATION-ID
```

`project init` の `--plan` と `--resume` はともに既定 null で、**ちょうど一方**を指定します。`--plan` は計画 JSON ファイル、新規の登録・最初の提示までです。キーは snake_case で、[完全な plan 例](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md)の実値をそろえます。開始に boss が必要で、新規の LocalPath は未存在にします。

`--existing` は既定 false。既存 checkout の開始時に `--plan` と併用し、履歴と origin を保つ経路を選びます。`.git` と remote 等価性が必要です。初期化済みの案件を再作成するフラグではありません。`--resume` 時には保存済みの計画を使うので、配置の変更をこのフラグで指示し直せません。

`--resume` は保存済み初期化 ID です。直前の提示に対する人間の承認後に1段を進めます。位置引数 ID を取る `project resume INITIALIZATION-ID` も同じ再開処理です。show は現在の保存状態を読み、present は提示を作る操作なので、単なる読取のつもりで乱用しません。

`project approve` の位置引数は初期化 ID ではなく提示の `event_id` です。`--result` と `--decision` は必須です。result は実際の判断内容、decision は進めるなら `approve`。`reject` を含む非承認の判断では段を進めません。各段の新しい提示について判断します。失敗時は[初回手順](001002_Maintenance_インストール_初回セットアップ.md)のとおり実ファイルと保存状態を照合します。

```sh
kk --registry-db /absolute/path/to/installation.db --actor boss --json project list
kk --registry-db /absolute/path/to/installation.db --actor boss --json project switch PROJECT-ID
```

list は登録済み案件と `selected`（最後に switch した ID）を返します。`project switch <id>` は完了案件の ID を記録してイベントを追加する legacy・情報用操作で、通常操作の対象を変更しません。Active な登録済み非 system Actor で使えます。

既存登録案件への marker 作成は次を使います。初期化完了時は自動作成されます。

```sh
kk --actor boss project mark --project-id PROJECT-ID --root /absolute/path/to/project
kk --project PROJECT-ID --actor boss --json list
```

`project mark` の `--project-id` は登録済み案件の ID が必須です。`--root` は省略時 cwd、`--force` は既定 false です。同じ ID の marker は保持し、異なる ID の上書きは force なしでは拒否します。不正 marker は force があっても読取エラーになります。返却された `path` と `project_id` を照合します。登録簿が別配置なら `--registry-db` の絶対パスも指定します。mark は root marker を作成する操作で、DB の移動や registry の保存先変更はしません。

案件側の Actor 登録の例です。共通指定をその project DB に合わせ、人間 boss が実行します。

```sh
kk --actor boss --json actor register operator --kind manual
kk --actor boss --json actor register worker --kind cli --cli codex --display-name '作業担当'
kk --actor boss --json probe worker
```

位置引数は新しい Actor ID、`--kind` は必須です。保守で使う human / manual は Active、cli / api は Disabled から始まり、worker 種別では `--cli` が必須です。非 worker に cli を付けられません。`--display-name` 省略時は ID が表示名です。`probe` は `actor probe` と同じ boss 専用操作で、認証成功かつ error なしで有効化します。終了0だけでは成功と判断せず、`is_authenticated` と `error`、保存された版・モデルを確認します。API worker は契約と unsupported スタブまでで、実行可能と扱いません。CLI 登録に top-level タグを設定する引数はないため、auditor の相談口用登録は[スキルパックの導入手順](../../distribution/skill-pack-v1/README.md)等の対応経路と調整します。

## version と doctor

```sh
kk version
kk --actor auditor --json doctor
```

`version` に追加の必須引数はありません。この実装の表示は `0.1.0` で、schema やコミットを証明するものではありません。DB の準備や移行も行いません。PATH と実際に起動した payload の checksum／ソース ref を合わせて確認します。

doctor に診断を修復へ変えるオプションはありません。Active な登録済み非 system Actor と正しい対象パスが必要です。移行せず所見を返し、終了0は診断処理の成功です。深刻度と証拠の読み方、経過観察と停止の境界は[日常診断](004000_Maintenance_日常保守_doctorの読み方と対処.md)を参照してください。DB が読めず終了1なら、正常所見として扱いません。

## snapshot と outbox

snapshot は進捗ビューアー向けの形式2 JSON です。DB のバックアップ、原 ZIP の保全版、会話の復旧資料とは別です。

```sh
kk snapshot --out /absolute/path/to/viewer/project.json --full
kk --actor auditor project outbox
kk --actor boss project outbox /absolute/path/to/viewer/project.json
kk --actor boss project outbox off
```

`--out` は snapshot で必須です。help には `--out-path` も出ますが、現 CLI の事前検査が `--out` を要求するため、この綴りを使います。相対 out はシェルの cwd 基準です。出力親は既存かつ書込可能にし、datastore のディレクトリと MewMew の外に置きます。保護先への書込みは拒否されます。

`--full` は既定 false。通常は watermark（events の最大 rowid）が前回と同じなら `result=unchanged` で既存ファイルを保ちます。形式1の旧 JSON を形式2へ更新したい場合、またはイベントを増やさず現行指示書だけを編集した場合に full で再生成します。成功時は出力と返却結果を確認し、失敗時は親の権限、保護領域、選択 DB とエラーを調べます。読取 transaction と一時ファイル rename で公開し、DB 移行やイベント追加はしません。Actor 指定は不要です。

`project outbox` の位置引数は既定 null で、未指定なら現在の設定か `not set` を表示します。表示は Active 非 system Actor、設定・解除は Active human boss が必要です。パス指定は初回出力を直ちに試み、以後は成功した CLI コマンドでイベント watermark が進んだときに再出力します。相対パスは snapshot と異なり **workspace 基準**です。親と保護領域の条件は同じです。

`off` は解除ですが最後の JSON は残します。設定時の初回出力が失敗しても設定自体は保持されます。outbox の失敗は stderr の1行警告で、元コマンドの結果と終了コードは保持されるので両方を確認します。次に watermark が進む成功コマンド、または同じパスの再設定で再試行します。読取だけの通常操作は再試行を保証しません。Host／パネルの変更はこの CLI 自動出力を直接起動せず、snapshot 自体も明示 out にだけ出します。

## 文脈の再生成と GC

```sh
kk --actor auditor --json context
kk --actor auditor --json context gc --keep 5 --min-age-hours 24 --dry-run
```

context は現在の DB から6文脈を再生成します。過去の会話や文脈の復元ではありません。gc の `--keep` は既定5・最小1、`--min-age-hours` は既定24・有限の0以上、`--dry-run` は既定 false です。current・最新 keep 件・猶予内のどれかなら保持します。0時間で時間保護を外す前に長時間の読み手を確認します。dry-run の予定を読み、同じ値で dry-run を外した明示実行後に結果と doctor を確認します。検査で拒否された領域は手で消さず、[整理の節](004001_Maintenance_日常保守_データの整理.md)に沿って調べます。

## ZIP と文書の保全・復元

```sh
kk --actor auditor --json archive KKT-0001 --action maintenance --files src/example.cs
kk --actor auditor --json archive preserve ARCHIVE-UUID
kk --actor auditor --json archive restore ARCHIVE-UUID
kk --actor auditor --json document capture Instructions/task.md
kk --actor auditor --json document versions Instructions/task.md
kk --actor auditor --json document restore Instructions/task.md --version 1 --out /absolute/path/to/recovery/task.md
```

例の ticket・ファイル・UUID・ref・版は実在する対象に置換します。最初の archive は原 ZIP・manifest・entry bytes を新規保全します。`--action` は必須、小文字 ASCII 英数字／underscore の1〜64文字。`--files` も必須で workspace 相対のファイルまたはディレクトリを指定します。複数ファイルは `--files path1 path2` と渡せます。通常の手動 action は実行ごとに新しい連番になるため、整理のために無目的に繰り返しません。

自動アーカイブ警告からのリトライでは、警告の `action_token` をそのまま action、`files` をそのまま files にします。report 等の UUID token は同 ticket/token で既存 archive を返し、ZIP・連番・ArchiveBuilt を重複させません。確定した report／verdict／accept は再実行しません。生成 Actions JSON 自体が欠けた場合は、[運用手順](../../docs/operations.md)どおり DB の確定レコードから復旧する必要があり、内容を想像して埋めません。

preserve／restore の位置引数は archive UUID で、ticket ID ではありません。preserve は既存の原 ZIP を検証し DB へ保全、再実行では検証のみです。restore は DB 内の参照・hash・size を検証し、再圧縮せず記録済み zip_path へ原 ZIP を出します。別の出力先オプションはありません。一致する既存 ZIP は保持して ArchiveRestored を追記、不一致は上書きせず失敗します。失敗時は証拠を残し、保存先・DB 内の保全版・現物を調べます。

文書の位置引数は MewMew 相対 ref です。絶対パス・トラバーサル・symlink による逸脱を拒否します。capture は現物を採取し、同じ最新版なら増版せず、変化時だけ次版を保存します。versions で利用可能な版を先に読みます。restore の `--version` は既定 null（最新）、指定するなら保存済みの版番号です。`--out`（別名 `--output`）は必須で、相対なら workspace 基準。既存出力は一致していても上書きせず、元の ref へ自動書戻しもしません。成功した原バイトと期待する保存版を照合します。未採取の文書は復元できません。

## アンカー

```sh
kk --actor auditor --json anchor init
kk --actor auditor --json anchor checkpoint
```

追加の必須引数や独自オプションはなく、共通指定と Active 非 system Actor を使います。init は新規設定、checkpoint は検証後の世代追記と固定 Git projection 更新です。DB は読み取り専用で migration しません。既存設定の上書きや不正行の自動切詰めはしません。成功時の世代と projection 出力を読み、不一致や部分失敗では[アンカーの扱い](003001_Maintenance_バックアップと復旧_アンカーの扱い.md)に沿って元資料を保全します。

## build.sh と配布物

リポジトリのルートから実行する例です。スクリプト自体は任意 cwd から呼べます。

```sh
./build.sh --help
./build.sh --build-only
./build.sh
```

先頭の `--help` は使い方を表示して終了します。先頭の `--build-only` は Release の `dotnet build` だけを実行する切替です。追加引数は dotnet build へ渡されます。RID や導入先を選ぶ専用フラグはありません。

引数なしは Release ビルドと5 RID（osx-arm64 / osx-x64 / win-x64 / linux-x64 / linux-arm64）の self-contained publish・梱包です。.NET 10 SDK、Git、tar、zip、shasum、必要な NuGet 接続を用意します。CLI・Host・SkillPack の各フォルダを含み、single-file・trim・AOT は無効です。`artifacts/releases/` に `MeOwVERsE-<RID>.zip`、各 `.zip.sha256`、集約 `SHA256SUMS` の計11ファイルを出し、checksum を照合します。

処理途中の失敗はそのログと対象 RID を調べます。生成成功時に前回の releases を置換するため、残したい前回版は先に退避します。`docs/` と `distribution/` は HEAD の追跡ファイル、README・LICENSE とトップレベルへコピーするインストーラは作業ツリー由来です。現 build.sh は `Documents/` を梱包対象に含めません。本巻を zip 内に同梱したと仮定せず、リポジトリ側で参照してください。外部公開用は承認済み clean checkout を使います。生成は署名・OS パッケージ化・公開を実行しません。生成合格と各 OS での実行確認も別です。

## dotnet tool のローカルフィード経路

.NET 10 SDK と runtime のある端末で、ルートから実行します。nuget.org 公開済みの製品を検索する手順ではありません。

```sh
dotnet pack src/Cli/MeOwVERsE.Cli.csproj --configuration Release
dotnet tool install MeOwVERsE.Cli --version 0.1.0 \
  --source "$PWD/artifacts/nuget" --tool-path "$PWD/artifacts/kk-tool"
./artifacts/kk-tool/kk version
./artifacts/kk-tool/kk --help
```

`--configuration Release` は生成構成を明示します。csproj の版は 0.1.0、生成先は `artifacts/nuget/MeOwVERsE.Cli.0.1.0.nupkg`、コマンドは kk です。`--version` はここでは dotnet tool の選択版で、CLI の情報表示とは別です。実際の対象版が変わったら生成物と指定を合わせます。

`--source` はローカルフィードを明示し、`--tool-path` はグローバル導入や既存 kk と分離した配置先を明示します。成功時は指定先の kk で確認し、任意 cwd から使うならその絶対パスを PATH に加えます。失敗なら生成 nupkg、指定版、配置権限、runtime の探索を確認します。

再導入は対象を確認して次で除去し、pack／install を実行し直します。

```sh
dotnet tool uninstall MeOwVERsE.Cli --tool-path "$PWD/artifacts/kk-tool"
```

uninstall はその tool-path の CLI 配置を除去します。旧版へ戻す必要があるときは、除去前に旧パッケージも保存します。この経路は CLI 単体で、Host・SkillPack・配布文書は self-contained zip の経路を使います。

根拠: [CLI](../../src/Cli/Program.cs)、[SnapshotExporter](../../src/Cli/Infrastructure/SnapshotExporter.cs)、[SnapshotOutbox](../../src/Cli/Infrastructure/SnapshotOutbox.cs)、[文書 CLI](../../src/Cli/Application/DocumentCommands.cs)、[build.sh](../../build.sh)、[CLI csproj](../../src/Cli/MeOwVERsE.Cli.csproj)、[README](../../README.md)、[運用手順](../../docs/operations.md)。
