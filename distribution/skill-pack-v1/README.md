# MeOwVERsE スキルパック v1

このフォルダが配布単位。MeOwVERsE は、指示→実行→証拠付きレポート→監査→人間の受理を記録するチケットシステム。人間を boss、最終監査 AI を auditor、実行担当を operator、作業エージェントを worker と呼ぶ。

## 導入（本体の事前知識は不要）

1. .NET 10 SDK と Git が使える端末に、本パックを含む MeOwVERsE の同じ版のリポジトリを展開する。`src/`、`Directory.*.props` と本フォルダの相対配置を保つ。v1 はソース同梱の配布物で、host フォルダだけでは動かない。初回 restore は NuGet 接続を要する。
2. `MEOWVERSE_SOURCE` にその絶対パスを設定する。以下は bash/zsh 用。別シェルでは同等の環境変数を使う。

   ```sh
   export MEOWVERSE_SOURCE=/absolute/path/to/MeOwVERsE
   dotnet build "$MEOWVERSE_SOURCE/distribution/skill-pack-v1/host/MeOwVERsE.SkillPack.csproj"
   ```

3. エージェントのスキル検索ディレクトリへ `skills/` 内の3フォルダを**それぞれフォルダごと**コピーする。例: Codex の `${CODEX_HOME:-$HOME/.codex}/skills/` の下に `meowverse-auditor/`、`meowverse-operator/`、`meowverse-initialize/` を置く。既存の同名スキルは先に比較し、無断で上書きしない。スキル再読込／セッション再起動後に名前が認識されることを確認する。ネイティブなスキル機構がないエージェントには、必要な `SKILL.md` と、そこから参照するファイルを明示して読むよう指示する。ChatGPT へは同ファイルを添付し、ローカル実行担当が JSON 要求を host へ渡す。未接続の MCP ツールがあるとは仮定しない。
4. 各役へ `prompts.md` の開始プロンプトを渡す。初期化は `meowverse-initialize` から開始する。通常監査・運用の前に役割ごとのスキルも読む。対象 DB・workspace・MewMew の絶対パスと Actor ID は人間の導入担当から受け取る。

## 空の環境の準備（人間の導入担当）

本体のインストール登録簿 DB と、各プロジェクトのチケット DB は別物。初期化前は前者を使う。専用の既存ディレクトリ（例 `/tmp/meowverse-demo`）を作り、下の JSON を `bootstrap.json` に保存する。3つのパスは実際の絶対パスへ置換する。

```json
{
  "operation": "bootstrap",
  "db": "/tmp/meowverse-demo/installation.db",
  "workspace": "/tmp/meowverse-demo",
  "mew_mew": "/tmp/meowverse-demo/MewMew",
  "actor": "boss"
}
```

```sh
dotnet run --project "$MEOWVERSE_SOURCE/distribution/skill-pack-v1/host/MeOwVERsE.SkillPack.csproj" -- bootstrap.json
```

これは未導入の Actor 登録簿専用の導入操作（本体が既定登録する excluded な gemini / claude-code のみ許容）。human boss、手動連携 auditor（Active + `top-level`）、手動 operator を登録する。再実行は拒否する。既設環境では実行せず、導入担当が `RegistryService.RegisterActor` 等で実際の Actor を登録・確認する。CLI worker の登録には本体の認証済み probe とモデル登録が別途必要で、ここで作る manual operator は worker を代用しない。Actor ID は信頼されたローカル呼出者の名乗りであり、OS 認証や暗号署名の仕組みではない。AI が boss を名乗って承認してよいという意味ではない。

## JSON アダプター

毎回1つの要求 JSON ファイルを上の `dotnet run ... -- request.json` に渡す。成功は JSON と終了0、失敗は `{"error":"..."}` と終了1。出力 JSON を保存する場合は `dotnet build` 後に `dotnet run --no-build ...` を使い、ビルドログとの混在を避ける。DB の親ディレクトリは事前に作る。workspace は ContextFiles が書き込まれる対象である。

全要求に `operation, db, workspace, mew_mew, actor` が必須。追加フィールドは下表。未知のフィールド・整数 enum は拒否する。要求ファイルは JSON として保存し、本文をシェルのコマンドへ展開しない。

| operation | 追加フィールド | 実際の委譲先 |
|---|---|---|
| `pull_context` | `ticket`（省略可） | `ConsultService.PullContextAsync` |
| `propose_instruction` | `ticket`, `body` | `ConsultService.ProposeInstruction` |
| `submit_verdict` | `ticket`, `decision`, `body`, `model`, `session`; `reason_code`, `reason_location`, `reverses`（必要時） | `ConsultService.SubmitTopVerdict` |
| `append_note` | `body`, `importance`（low/normal/high/critical、既定 normal）, `ticket`（省略可） | `ConsultService.AppendNote` |
| `list_proposals` | `ticket`（省略可） | `ConsultService.ListProposals`（top-level Actor が取得して operator へ渡す） |
| `resolve_proposal` | `proposal`（UUID）, `approve`（boolean） | `InstructionProposalService.Resolve`（boss 限定） |
| `generate_prompt` | `proposal`（UUID） | `InstructionProposalService.GeneratePromptAsync`（Active Actor） |

最初の4つがトップレベル口。残りは導入・受け渡し支援であり、その口を拡張するものではない。本体 CLI に `kk pull_context` / `kk propose_instruction` は存在しない。本パックの adapter を使うか、接続済みサービス API を使用する。

例: bootstrap.json の共通フィールドを維持し `operation` を `pull_context`、`actor` を `auditor` に変更する。判定例:

```json
{
  "operation": "submit_verdict",
  "db": "/absolute/path/to/project.db",
  "workspace": "/absolute/path/to/project",
  "mew_mew": "/absolute/path/to/project/MewMew",
  "actor": "auditor",
  "ticket": "KKT-0001",
  "decision": "reject",
  "body": "報告の件数と実測が不一致。証拠: Reports/check.log",
  "model": "actual-model-id",
  "session": "actual-audit-session-reference",
  "reason_code": "evidence_mismatch",
  "reason_location": "report:検証結果"
}
```

各 JSON の ID・パスは返された実値へ変更する。架空の署名や証拠を提出しない。`decision` は accept/reject/fail/reverse。reverse は `reverses` に元 verdict UUID を指定する。結果の実効性や状態制約は既存 JudgmentService が検証する。

## 本体 CLI の呼び方

文書内の `kk` は次のシェル関数の略であり、別の実行ファイルのインストールを要しない。

```sh
kk() { dotnet run --project "$MEOWVERSE_SOURCE/src/Cli/MeOwVERsE.Cli.csproj" -- "$@"; }
kk --help
```

通常運用では `kk --db <project-db> --workspace <project-root> --mew-mew <project-root>/MewMew --actor <actor-id> --json <command>` と明示する。初期化だけは `--registry-db <installation-db>` を使う。環境変数やカレントディレクトリの自動探索に依存しない。
