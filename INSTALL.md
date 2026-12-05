# インストール

MeOwVERsE（コマンド名 `kk`）の最短の導入手順です。詳しい説明は [クイックインストール](docs/guide/quick-install.md) と [README](README.md) を参照してください。

## 前提

- Git
- 利用する worker CLI／API の認証（OpenCode、Codex、AGY など、使うものだけ）
- self-contained 版の配布物を使う場合、.NET runtime の別途導入は不要です

## 手順

1. GitHub の [Releases](https://github.com/medamap/MeOwVERsE/releases) から、OS・CPU に合うアーカイブ（`MeOwVERsE-<RID>.zip`。RID は `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64` / `linux-arm64`）と `SHA256SUMS` を取得します。
2. チェックサムを照合します（macOS / Linux の例）。

```sh
shasum -a 256 -c SHA256SUMS
```

Windows では `Get-FileHash -Algorithm SHA256` の結果を `SHA256SUMS` と照合します。

3. 専用ディレクトリへ展開し、同梱のインストーラを実行します。

```sh
unzip MeOwVERsE-osx-arm64.zip
sh MeOwVERsE-osx-arm64/install.sh
```

Windows では `Expand-Archive` で展開後、`install.ps1` を PowerShell で実行します。

4. 導入先（`~/.local/bin`、Windows は `%USERPROFILE%\.local\bin`）を PATH に加え、確認します。インストーラは PATH を自動変更しません。

```sh
export PATH="$HOME/.local/bin:$PATH"
kk version
kk --help
```

導入先の実体は `~/.local/lib/meowverse/` です。再導入時にはこのアプリ専用フォルダが置き換わります。DLL・native library を含むフォルダ全体を保持してください。

## 次に読む文書

- [クイックインストール](docs/guide/quick-install.md): 導入からプロジェクト初期化までの流れ
- [MeOwVERsE ガイド](docs/guide/README.md): 概念と使い方の案内
- [運用手順](docs/operations.md): 監査、引き継ぎ、委任、復旧などの実務手順
- [スキルパック v1](distribution/skill-pack-v1/README.md): AI エージェント側の開始手順と JSON アダプター
