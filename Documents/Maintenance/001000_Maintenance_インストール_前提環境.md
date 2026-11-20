# 001000 前提環境

MeOwVERsE はローカル端末で動く C# / .NET 10 と SQLite の道具です。SQLite はファイルに記録するデータベースで、別の DB サーバーを立てる導入手順ではありません。CLI はコマンドを実行する端末、Nyajesty Host は localhost 専用の運用 UI で動きます。単一ホストのローカルファイルシステムを前提に扱い、複数ホストやネットワーク共有での安全性を推定しません。

self-contained は .NET runtime（プログラムを実行する土台）を配布物に含む方式です。.NET を別途導入する必要はありません。ソースから作る場合は .NET 10 SDK（ビルドに使う道具一式）、Git、初回の NuGet 接続が必要です。dotnet tool の経路は .NET 10 SDK と .NET 10 runtime が必要です。Git と worker CLI の実体・認証は self-contained にも付属しません。remote 作成などを使う段では対象に合う `gh` / `glab` の認証・権限も確認します。

RID は OS と CPU の組合せを表す配布識別子です。checksum は受け取ったファイルの破損や取り違えを照合する検査値です。`build.sh` とインストーラの対応は次のとおりです。「生成できる」と「その端末で運用できた」を分けて読みます。

| 対象 | RID | 確認できている範囲 |
|---|---|---|
| macOS / Apple Silicon | osx-arm64 | ADD-02 の記録に zip 導入、CLI・SQLite・Host の実行確認あり。本巻作成時も同 RID でソースの Release ビルドと CLI help を確認 |
| macOS / Intel | osx-x64 | ADD-02 で publish・zip・内容・checksum を確認。対象端末での実行は本巻では未確認 |
| Windows / x64 | win-x64 | 同上。PowerShell インストーラの実行も本巻では未確認 |
| Linux / x64 | linux-x64 | publish・zip・内容・checksum までの既存確認。対象端末での実行は本巻では未確認 |
| Linux / ARM64 | linux-arm64 | 同上。インストーラは aarch64 / arm64 を認識 |

具体的な OS の最低版や Linux ディストリビューション別の合格表は、リポジトリで確定した一覧を確認できません。対象機で導入と診断を行い、その結果を導入記録に残してください。他4 RID の実行を Mac の結果で代用しません。

ソースを使う端末では、まず次を実行します。

```sh
dotnet --info
git --version
```

SDK と runtime の一覧に .NET 10、Git の版が表示されれば前提確認が進められます。見つからない場合は PATH と実際の導入先を確認します。Homebrew 等の標準外の配置で dotnet tool が runtime を見つけない場合は、`dotnet --info` にある実体と `shared/` の配置を確かめ、必要な `DOTNET_ROOT` を設定します。端末固有のパスを他人へそのまま渡しません。

[次節](001001_Maintenance_インストール_配置の決め方.md)で配置と導入経路を選びます。

根拠: [README](../../README.md)、[build.sh](../../build.sh)、[Unix インストーラ](../../distribution/packaging/install.sh)、[Windows インストーラ](../../distribution/packaging/install.ps1)、[設計 MV4](../../docs/MeOwVERsE_MV4_データ設計.md)。既存の実測記録は [.NET／Mac 確認](../../docs/MeOwVERsE_KKT-0102_Mac実地確認チェックリスト.md)と、本巻レポートに記した ADD-02 報告を参照します。
