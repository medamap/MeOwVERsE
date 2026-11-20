# 001001 配置の決め方

道具を入れる場所と、プロジェクトの記録を置く場所を先に分けましょう。workspace は案件の作業ルートです。インストーラは `~/.local/bin/kk`（Windows は `kk.cmd`）と `~/.local/bin/meowverse/` を使用します。後者には `cli/`、`host/`、`skill-pack/`、`docs/`、`distribution/`、README、LICENSE、RID が入り、再導入時にフォルダを置き換えます。自分の DB や設定資料をこのアプリ専用フォルダへ保存しません。

| 保存対象 | 配置と役目 |
|---|---|
| installation DB | 人が決めた絶対パスの登録簿。例は `/absolute/path/to/installation.db`。導入時 Actor、初期化の進行、完成案件の保存先、選択状態を記録 |
| project DB | 各案件の `<project-root>/<datastore>/project.db`。チケット・イベント・判定・採取文書・保全済み ZIP 等の本体 |
| MewMew | ウィザードでは `<project-root>/MewMew/`。指示・報告・Archive 等の現物。小文字の `.mewmew` とは区別 |
| 文脈 | `<project-root>/ContextFiles` と `.context-generations/`。現在の DB から作る読み物とその世代 |
| アンカー | `<project-root>/.mewmew-anchor/` と固定の `MewMew/anchor-projection.json`。確定した履歴の照合資料 |

`datastore` は plan で決める相対ディレクトリ名です。`datastore` という名前が全プロジェクトの固定値ではありません。CLI の自動探索は別の慣例で、現在位置から上へ最寄りの `.mewmew` ディレクトリを探し、そこをルートとして `.mewmew/project.db` と `MewMew/` を補います。plan で別名を選んだ案件には、登録簿選択または明示パスを使います。探索も登録簿もない場合の workspace は cwd、MewMew はその下の `.mewmew` です。DB 自体には普遍的な既定の保存先はありません。

配布 URL と公開済みバイナリは README では準備段階です。存在を前提にせず、承認された同じ版の zip と checksum を受け取るか、ソースから生成します。Apple Silicon 用を受け取った場合、zip とその `.sha256` のあるディレクトリで次を実行します。

```sh
shasum -a 256 -c MeOwVERsE-osx-arm64.zip.sha256
unzip MeOwVERsE-osx-arm64.zip
sh MeOwVERsE-osx-arm64/install.sh
export PATH="$HOME/.local/bin:$PATH"
kk version
kk --help
```

照合が `OK`、導入先の表示、`version` と help の正常終了を確認します。照合に失敗した zip は導入せず、受取元・組合せ・破損を確認します。RID の拒否なら OS/CPU を合わせます。DLL と native library（OS ごとの実行部品）を含むフォルダ全体を保ちます。PATH は自動変更されないため、`kk` が見つからないときは導入先とシェル設定を確認します。

Windows では PowerShell で `Get-FileHash -Algorithm SHA256` の結果を `.zip.sha256` と照合し、`Expand-Archive` で展開後、同梱 `install.ps1` を実行します。`$HOME\.local\bin` を PATH に追加し `kk version` を確認します。Host は `meowverse/host/MeOwVERsE.Host`、JSON アダプターは `meowverse/skill-pack/MeOwVERsE.SkillPack`（Windows はそれぞれ `.exe`）です。

ソースなら README と同じ配置でビルドします。

```sh
export MEOWVERSE_SOURCE=/absolute/path/to/MeOwVERsE
cd "$MEOWVERSE_SOURCE"
./build.sh --build-only
kk() { dotnet "$MEOWVERSE_SOURCE/src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll" "$@"; }
kk version
kk --help
```

Release ビルド成功と CLI の出力を確認します。失敗時は .NET 10 SDK、NuGet 接続・キャッシュの書込権限、依存復元ログを調べます。配布用の全 RID zip 生成と、CLI 単体をローカルフィードから導入する dotnet tool は[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)に手順と引数をまとめました。

根拠: [README](../../README.md)、[build.sh](../../build.sh)、[CLI の選択処理](../../src/Cli/Program.cs)、[ウィザードの保存先](../../src/Cli/Infrastructure/ProjectWorkspace.cs)、[インストーラ](../../distribution/packaging/install.sh)。
