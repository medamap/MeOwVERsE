# ISSUE-BRIDGE-4 ワーカー報告

チケット: MCT-0079 ISSUE-BRIDGE-4: kk issue publish の橋用タイトル／本文の上書きファイル
ワーカー: MiniMax（MiniMax-M3.1-Flash、1セッション、2026-12-30）
作業ブランチ: `ticket/MCT-0079`（checkout 済み。commit はしていない）

## 1. 実装したもの

`kk issue publish` が読む本文とタイトルを、橋専用の上書きファイルで差し替えられるようにした。上書きファイルが**無いときは従来どおりの挙動**（タイトル＝チケット名、本文＝指示書の内容）を保つ。

### 1.1 置き場所と形式

- 置き場所: 指示書ファイルと同じディレクトリで、指示書ファイル名へ `.issue.md` を付けたファイル（`Instructions/FOO_instruction.md` → `Instructions/FOO_instruction.issue.md`）。
  - 指示書の**指示書ファイル名そのものに `.issue.md` を付けた** `FOO_instruction.md.issue.md` も上書きファイルとして扱う（指示書 §1.1 の文言と §1.1 の例が読み 方として二義的なため、両方を受け入れる形にした。両方がある場合は拡張子を外した側の名前が優先）。
- 形式: 最初の非空行が Issue のタイトル（先頭の `# ` は取り除く。`#` だけ／`# ` だけの行は「空のタイトル行」として扱う）。残り全体が Issue の本文（タイトル行の直後の空行は読み飛ばし、末尾の空白は落とす）。

### 1.2 publish の振舞い

| 上書きファイル | タイトル | 本文 |
|---|---|---|
| 無い | チケット名（従来どおり） | 指示書ファイルの内容 ＋ 末尾のマーカー（従来どおり） |
| ある | 上書きファイルの最初の非空行 | 上書きファイルの残り ＋ **従来どおりの位置**（末尾）にマーカー |
| あるがタイトル行が空 | — | 発行せず、理由つきの1行エラーで非ゼロ終了。Issue も external_refs の記録も残さない |

マーカーの付け方（`<!-- kk: ticket=<id> project=<project-id> -->` を本文の末尾に置く）は、上書きの有無によらず従来どおり。

## 2. 変更ファイル

### 2.1 変更

| ファイル | 内容 |
|---|---|
| `src/KittenKitten/Vcs/Domain/IssueBridge.cs` | `IssueBridgeOverride`（記録型）を追加。上書きファイルの探索（`Find` / `Candidates`）と形式の解析（`Parse`、空タイトル行は `InvalidDataException`）。 |
| `src/KittenKitten/Vcs/Application/IssueBridgeService.cs` | 指示書のパスも返すように `ReadInstruction` を整理し、上書きファイルがあるときだけタイトルと本文を差し替える。登録は従来どおり成功後のみ。 |
| `src/Cli/Program.cs` | `issue publish` のヘルプ文に上書きファイルの仕様を追記（機能的行为の変更なし）。 |
| `docs/ISSUE-BRIDGE_design.md` | §3（§3-1／§3-2／§3-3）を復旧し、§3-2-1「橋用タイトル／本文の上書きファイル（ISSUE-BRIDGE-4）」の仕様を追記。 |

### 2.2 新規（テスト）

| ファイル | 件数 | 内容 |
|---|---|---|
| `tests/MeOwVERsE.Tests.Domain/IssueBridgeOverrideTests.cs` | 9 | 解析規則（タイトル行・本文・`# ` 除去・空タイトル行の拒否）、置き場所、publish への差し替え、上書きなし・ありの挙動、指示書が無傷であること。 |
| `tests/MeOwVERsE.Tests.Contract/IssueBridgeOverrideContractTests.cs` | 2 | external_refs への登録（スキーマ v29 のまま・role=bridge_issue）、空タイトル行で行が空のまま・ホストを呼ばないこと。 |
| `tests/MeOwVERsE.Tests.E2E/IssuePublishOverrideCliTests.cs` | 4 | CLI スタブ＋一時 DB で、上書きありの発行（タイトル／本文の一致・external_refs への登録）、上書きなしの従来どおりの発行、空タイトル行での失敗（ホスト未呼び出し・記録なし）、`instruction.md.issue.md` 形式の受理。 |

### 2.3 変更していないもの

- スキーマ: **v29 のまま**（移行の追加・削除なし）。
- 実際の GitHub／GitLab への接続: **なし**（CLI スタブのみ）。
- インストール済みの `kk` の利用: **なし**。
- 他プロジェクト（CSCP／Legacy89DiskKit／OHM）の実 DB の読み書き: **なし**（一時ディレクトリの一時 DB のみ）。
- Devin への接触: **なし**。
- `kk issue sync`（ISSUE-BRIDGE-3）: 変更なし。
- 指示書ファイルそのものの形式: 変更なし（上書きは別ファイル）。

## 3. テスト結果（実測）

`NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US` を付けて実行。

| スイート | 改正前 | **今回** | 差 | 結果 |
|---|---|---|---|---|
| `tests/MeOwVERsE.Tests.Domain` | 755 | **764** | +9 | **764/764 成功**（0 失敗・0 スキップ） |
| `tests/MeOwVERsE.Tests.Contract` | 523 | **525** | +2 | **525/525 成功**（0 失敗・0 スキップ） |
| `tests/MeOwVERsE.Tests.E2E` | 447 | **451** | +4 | **451/451 成功**（0 失敗・0 スキップ） |
| 適合 `--self-test` | 515 | **515** | **±0（不変）** | **515/515 成功**（0 失敗） |

- self-test は 515/515 で不変。フィクスチャ（`tests/conformance/v1/`）と `manifest.json` は無変更。
- ビルド警告は既存のもののみ（`ManualDisposalTests.cs` の xUnit2029／xUnit2031、`CorrectionCliTests.cs` の xUnit1031）。今回の変更に由来する新規警告はない。

### 3.1 実行コマンド

```
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.Domain/MeOwVERsE.Tests.Domain.csproj --nologo -v q
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.Contract/MeOwVERsE.Tests.Contract.csproj --nologo -v q
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.E2E/MeOwVERsE.Tests.E2E.csproj --nologo -v q
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

## 4. 受け入れ条件への対応

| 受け入れ条件 | 対応 | 結果 |
|---|---|---|
| 上書きファイルありで、スタブが受け取るタイトル／本文が上書きファイルの内容と一致し、external_refs に登録される | E2E ISSUE-BRIDGE-4/1、Domain /1・/6、Contract /10 | ✅ |
| 上書きファイルなしでは従来どおり発行できる（既存の publish テストがそのまま通る） | 既存の ISSUE-BRIDGE-2 の各テストが無変更で全緑。加えて E2E ISSUE-BRIDGE-4/2、Domain /7 | ✅ |
| タイトル行が空の場合は失敗し、Issue も記録も残さない | E2E ISSUE-BRIDGE-4/3（ホスト未呼び出し・ref list 0 件・show の external_refs 0 件）、Domain /8、Contract /11 | ✅ |
| 全スイート全緑 | Domain 764／Contract 525／E2E 451 すべて成功 | ✅ |
| self-test 515/515（不変） | 515/515。フィクスチャ無変更 | ✅ |
| 対象ファイルのみの変更 | 2.1／2.2 のとおり | ✅ |
| スキーマ変更なし | v29 のまま | ✅ |
| 設計 §3-2 へ上書きファイルの仕様を追記 | `docs/ISSUE-BRIDGE_design.md` §3-2-1 に追記 | ✅ |

## 5. 未決事項

1. **上書きファイル名の二義性（指示書 §1.1）**。指示書は「指示書ファイル名＋`.issue.md`」と書きつつ、例は `FOO_instruction.md` → `FOO_instruction.issue.md`（拡張子を外した側）である。実装は**両方を受け入れる**（拡張子を外した側を優先）ことで解消し、設計 §3-2-1 にも両方を明記した。片方に絞る判断が boss から出たら、探索候補を1つに縮める（Domain の `IssueBridgeOverride.Candidates` のみの変更で済む）。
2. **設計メモ §3 の実体がリポジトリ内に存在しない**。`docs/ISSUE-BRIDGE_design.md` は当初コミット `87a1850` の時点で `...[truncated 5124 chars]` という切り詰めマークとともに登録されていた（ISSUE-BRIDGE-1／3 のワーカー報告が同じ事実を記録している）。本チケットは指示どおり §3-2 へ追記する必要があるため、§3 見出しと §3-1／§3-3 の**要約**（正本は各指示書とワーカー報告）を復元して書き足し、§3-2-1 に上書きファイルの仕様を記した。切り詰めで失われた原文の復元ではなく、復元不能である旨を節の冒頭に注記している。元の切り詰め行（§2 末尾）は触っていない。
3. **実地確認（GitHub／GitLab 実物での上書きファイルの発行）は未実施**。本チケットは CLI スタブ＋一時 DB での確認までで、実際の GitHub へはアクセスしていない（指示の絶対規則どおり）。boss が Automation 作成後に実地発行する段取りは ISSUE-BRIDGE-2 の未決（Devin の実地確認）と同一の線上にあり、本チケットのスコープ外。
4. 上書きファイルの**本文の空**（タイトル行の後に本文が1行もない場合）はエラーにしていない。指示書の失敗条件が「タイトル行が空」のみであったため、本文が空でもマーカーのみの Issue として発行する。方針変更があれば Domain の解析1箇所の変更で足りる。
