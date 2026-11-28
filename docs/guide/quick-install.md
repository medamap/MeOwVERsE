# クイックインストール

**実装状況: 実装済み**

Releases のバイナリを使う最短の導入手順です。self-contained 版のため、.NET runtime の別途導入は不要です。必要なのは Git と、利用するコーディングエージェント側の認証だけです。

## 1. アーカイブの取得と照合

GitHub の Releases から、OS・CPU に合うアーカイブと `SHA256SUMS` を取得します。対象は `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64` / `linux-arm64` です。

macOS（Apple Silicon）の例:

```sh
shasum -a 256 -c MeOwVERsE-osx-arm64.zip.sha256
unzip MeOwVERsE-osx-arm64.zip
```

Windows x64 では `Get-FileHash -Algorithm SHA256` の結果を `.zip.sha256` と照合し、`Expand-Archive` で展開します。

## 2. インストール

```sh
sh MeOwVERsE-osx-arm64/install.sh
export PATH="$HOME/.local/bin:$PATH"
kk version
kk --help
```

Windows では同梱の `install.ps1` を PowerShell で実行し、`$HOME\.local\bin` を PATH に追加すると `kk`（`kk.cmd`）が使えます。

導入先は次のとおりです。再導入時はこのアプリ専用フォルダが置き換わります。

| 置き場 | 内容 |
|---|---|
| `~/.local/bin/kk` | 起動スクリプト（Windows は `kk.cmd`） |
| `~/.local/lib/meowverse/` | 本体一式（cli／host／skill-pack／文書） |

インストーラは PATH を自動変更しません。DLL や native library を含むフォルダ全体を保持してください（単体ファイルだけ抜き出すと動きません）。

## 3. 次の一歩

インストールが済んだら、プロジェクトの初期化に進みます。手順は [ハウトゥユーズ](how-to-use.md) と、スキルパックの [プロジェクト初期化の全手順](../../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md) が正本です。初期化には boss の判断と承認（`project approve`）が要る段があり、自動では完了しません。これは「人間が提示すべき情報を揃える」ための意図的な設計です。

## ソースから入れる場合

.NET 10 SDK がある環境では、リポジトリから `./build.sh` で配布物を生成できます。詳細はルート README の「ソースから（build.sh）」を参照してください。開発ツリーをそのまま本番用に使わず、承認した配布物を導入するのが原則です。
