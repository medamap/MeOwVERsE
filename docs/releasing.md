# GitHub ミラー開設と初回手動リリース

公開方針（boss 決定 2026-11-11）: GitLab は private の正本、GitHub は public の一方向ミラー、ライセンスは MIT。本書は boss の GitHub 認証後に別途実施する手順。KKT-0603 では開設・外部公開・push・Release 作成を行わない。ADD-02 のローカル配布物生成は実装済みである（2026-11-15、DOCS-RECONCILE 照合）。通常は [README](../README.md) の `./build.sh` で全 RID の zip と checksum を作成する。以下は単一 RID の手動生成経路としても利用できる。生成と外部公開は別の操作である。

## 1. 公開対象と認証

boss が公開用 owner/repository、初回の承認済みコミット、タグ、対象 RID を決める。チケット作業ツリーから直接公開せず、監査・受理された正本の clean な checkout を使う。公開対象の履歴・追跡ファイル・成果物を確認する。`.mewmew-bootstrap/`、実プロジェクトの DB、認証情報、未公開資料は配布対象にしない。`.gitignore` は過去にコミット済みの情報を消す仕組みではない。MIT 本文と依存パッケージのライセンス／必要な通知も確認する。

boss 自身が次を実行する（bash/zsh 例）。

```sh
gh auth login
gh auth status
```

以降の `OWNER/MeOwVERsE` は実際に承認された公開先へ変更する。GitLab の可視性・remote・保護設定は変更しない。

## 2. 空の public ミラーを開設する

```sh
gh repo create OWNER/MeOwVERsE --public --description 'MeOwVERsE / ミャーバース'
gh repo view OWNER/MeOwVERsE --json nameWithOwner,visibility,url
```

`--source` / `--push` を付けず、空の repository を作る。README や LICENSE を GitHub 側で自動生成しない。内容は正本から送る。

承認された正本 checkout で未使用の remote 名を確認して追加する。

```sh
git remote -v
git remote add github-public https://github.com/OWNER/MeOwVERsE.git
git push github-public refs/heads/main:refs/heads/main
gh repo edit OWNER/MeOwVERsE --default-branch main
```

これは外部公開を伴う、認証後の別作業。初回に公開するブランチは承認された main を明示する。`git push --mirror` / `--all` / `--force` はこの手順で使わない。将来の更新も正本から承認済み ref のみ送る。GitHub から private 正本への逆同期や、全ブランチ／全タグの自動ミラー設定は本書の作業に含まない。

## 3. ローカルで配布物を作る

.NET 10 SDK、Git、NuGet 接続、対象 RID の実行確認用環境を用意する。下は macOS Apple Silicon (`osx-arm64`) の例。他 RID は対象環境で別途検証してから添付する。この例は単一ファイル化・AOT・trim を行わず、native SQLite 等も含む publish フォルダ全体を配る。

承認されたコミットを checkout 済みで、作業ツリーが clean なことを確認して実行する。

```sh
git status --short
git rev-parse HEAD
./build.sh --build-only
dotnet test

release_stage=$(mktemp -d)
release_name=MeOwVERsE-v0.1.0-osx-arm64
release_root="$release_stage/$release_name"
mkdir -p "$release_root"
dotnet publish src/Cli/MeOwVERsE.Cli.csproj -c Release -r osx-arm64 --self-contained true -o "$release_root/cli"
dotnet publish src/Host/MeOwVERsE.Host.csproj -c Release -r osx-arm64 --self-contained true -o "$release_root/host"
dotnet publish distribution/skill-pack-v1/host/MeOwVERsE.SkillPack.csproj -c Release -r osx-arm64 --self-contained true -o "$release_root/skill-pack"
cp README.md LICENSE "$release_root/"
git archive --format=tar --output="$release_stage/documents.tar" HEAD docs distribution
tar -xf "$release_stage/documents.tar" -C "$release_root"
"$release_root/cli/MeOwVERsE.Cli" version
"$release_root/cli/MeOwVERsE.Cli" --help
```

版 `v0.1.0` は初回候補であり、実際のタグと `version` の出力を照合する。出力が違えば公開前に版を揃える。`release_stage` は新しい一時ディレクトリ。文書は `git archive` で承認済み HEAD の追跡ファイルだけを取り出し、ローカルビルドでできた bin/obj や bootstrap 資料の混入を避ける。依存する第三者ライセンス通知を確認して必要なファイルをここに加える。

パッケージ内の `distribution/skill-pack-v1/` は役割別文書の配布元として使う。ソース向け `dotnet run --project ...` の代わりに、バイナリ利用者は `skill-pack/MeOwVERsE.SkillPack <request.json>` を呼ぶ。同じ bootstrap／相談要求 JSON を使える。CLI は `cli/MeOwVERsE.Cli`、UI は `host/MeOwVERsE.Host`。ソースビルド手順を使う場合は同じタグのソース一式を別途取得する。

新しい一時 workspace／DB で bootstrap、CLI 初期化開始、チケットの登録・閲覧、JSON アダプター、localhost の UI をスモークする。実 worker の認証・probe がない環境では実 worker の疎通を検証済みとしない。SDK のある開発機で動いたことだけで、SDK のない利用環境での動作を保証しない。対象環境で確認した結果と未検証事項をリリースノートへ記す。

```sh
tar -czf "$release_stage/$release_name.tar.gz" -C "$release_stage" "$release_name"
(cd "$release_stage" && shasum -a 256 "$release_name.tar.gz" > SHA256SUMS)
(cd "$release_stage" && shasum -a 256 -c SHA256SUMS)
tar -tzf "$release_stage/$release_name.tar.gz"
```

展開先を変えて実行ファイル・DLL・native library・文書が揃うことも確認する。Windows 向けには対応 RID の `.exe` と全依存ファイルを含む zip 等を作り、対象 Windows 上で確認する。未検証 RID のアーカイブを用意したように記載しない。

## 4. 承認済みタグと draft Release

以下は公開担当が boss の認証・公開指示のもとで実行する。`v0.1.0` が未使用であること、HEAD が承認済み main のコミットであることを確認する。タグは正本で管理し、GitLab への通常 push は監査者の既存フローで行う。正本にタグが既にある場合は新規作成せず、そのコミットを検証する。

```sh
git tag -a v0.1.0 -m 'MeOwVERsE v0.1.0'
git show --no-patch v0.1.0
git push github-public refs/tags/v0.1.0:refs/tags/v0.1.0
```

`release-notes.md` をローカルに作り、対象コミット・版・RID・導入方法・実施した検証・既知の制約を記す。パスはその実ファイルへ変更する。

```sh
gh release create v0.1.0 "$release_stage/$release_name.tar.gz" "$release_stage/SHA256SUMS" \
  --repo OWNER/MeOwVERsE --verify-tag --draft \
  --title 'MeOwVERsE v0.1.0' --notes-file /absolute/path/to/release-notes.md
gh release view v0.1.0 --repo OWNER/MeOwVERsE
```

タグを先に送り `--verify-tag` を使うことで、別の既定ブランチ先頭への自動タグ作成を避ける。draft の本文・添付物と checksum を確認し、boss が公開を判断した後に実行する。

```sh
gh release edit v0.1.0 --repo OWNER/MeOwVERsE --draft=false
gh release view v0.1.0 --repo OWNER/MeOwVERsE
```

公開 URL、タグのコミット、asset 一覧、checksum、確認した環境を記録する。初回公開後に README の準備段階表記と Releases のリンクを実 URL へ更新する。

コマンド仕様: [gh repo create](https://cli.github.com/manual/gh_repo_create)、[gh release create](https://cli.github.com/manual/gh_release_create)、[dotnet publish](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-publish)。GitHub 認証・開設・push・公開操作は KKT-0603 では未実行。
