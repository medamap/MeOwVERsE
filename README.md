# MeOwVERsE / ミャーバース

AI エージェントの開発作業を、指示→実行→証拠付きレポート→監査→人間の受理として記録する、ローカルのチケットシステムです。C# / .NET 10、SQLite を使用します。

- **KittenKitten**: チケット、実行セッション、検証、署名付き判定を管理します。
- **MewMew / ZipDeKure**: 指示・報告・イベントと、manifest／ハッシュ付き成果物アーカイブを保持します。
- **Nyajesty**: localhost 専用の運用 Web UI（ボード、相談、handoff、Doctor）です。

boss（人間）→ auditor（最終監査）→ operator（実行管理）→ worker の役割で運用します。監査 accept と最終受理は別操作です。判定の署名は Actor・モデル・セッション・時刻への帰属とハッシュ連鎖であり、ログイン認証ではありません。

## 導入

### Releases のバイナリ

GitHub public ミラーと初回 Releases は準備段階です。現時点の配布 URL／公開済みバイナリはありません。公開後はミラーの Releases から OS・CPU に合うアーカイブと `SHA256SUMS` を取得し、照合して専用ディレクトリへ展開します。DLL・native library を含むフォルダ全体を保持してください。self-contained 版は .NET runtime の別途導入が不要です。Git と、利用する worker CLI／API の認証は別途必要です。

[初回手動パッケージ](docs/releasing.md)の構成は `cli/`、`host/`、`skill-pack/`。macOS/Linux の展開例:

```sh
export MEOWVERSE_BIN=/absolute/path/to/extracted-release
kk() { "$MEOWVERSE_BIN/cli/MeOwVERsE.Cli" "$@"; }
kk version
kk --help
```

Windows では各実行ファイルの `.exe` を使います。

### ソースから（build.sh）

.NET 10 SDK、Git、初回 restore 用の NuGet 接続が必要です。本リポジトリを展開して実行します（bash/zsh 等）。

```sh
export MEOWVERSE_SOURCE=/absolute/path/to/MeOwVERsE
cd "$MEOWVERSE_SOURCE"
./build.sh
dotnet test
kk() { dotnet "$MEOWVERSE_SOURCE/src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll" "$@"; }
kk version
kk --help
```

`build.sh` はソリューションの Release ビルドです。追加引数を `dotnet build` に渡します。配布物の作成や公開は行いません。

## 最小の使い方

1. **初期化**: [空環境の Actor 登録](distribution/skill-pack-v1/README.md) と [プロジェクト初期化の全手順・plan.json](distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md) に従います。`project init --plan` は提示までで、各段の boss 判断と `project approve` → `project init --resume` が必要です。完了後は `<project-root>/<datastore>/project.db` を使います。installation DB と混同しないでください。
2. **チケット**: 対象 DB の Active Actor、実在する指示書、登録・probe 済み worker を用意して登録します。Actor の登録にはサービス API の `RegistryService.RegisterActor` 等を使います。初期化はプロジェクト DB に boss のみ引き継ぐため、auditor・operator・worker はプロジェクト側にも登録が必要です。CLI に Actor 登録コマンドはありません。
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

## ドキュメントと開発

- [ドキュメント索引](docs/README.md): 設計 MV1〜MV9 と運用資料
- [運用手順](docs/operations.md): 監査、引き継ぎ、委任、ロールバック、Doctor
- [スキルパック v1](distribution/skill-pack-v1/README.md): 導入用 JSON アダプターと役割別の開始手順
- [ミラー開設・初回リリース](docs/releasing.md): boss 認証後に実施する手動作業

GitLab（poppo-farm/MeOwVERsE、private）が正本、GitHub は public の一方向ミラーとする方針です。既定ブランチ戦略は `main` → `develop` → `milestone/<id>` → `ticket/<ticket-id>`。設計 MV1〜MV9 はフィックス済み、実装は DM1〜DM6 を進行中です。ライセンスは [MIT](LICENSE)。
