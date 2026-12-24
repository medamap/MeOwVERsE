# ISSUE-BRIDGE-3 ワーカー報告 — kk issue sync

- チケット: MCT-0077（ISSUE-BRIDGE-3: kk issue sync）
- ブランチ: `ticket/MCT-0077`（コミットはしていない。監査者が行う）
- 本報告の版: 是正（correction）対応後の最終版
- 実施: ワーカー（MiniMax）セッション

## 1. 監査指摘の要約

ISSUE-BRIDGE-3 の実装は作業ツリーに揃っているが、判定規則（`IssueBridgeStateRule.Decide`）に1件の是正が出された。

1. **橋状態の割り当てが逆**。ドラフトの PR／MR とオープン（非ドラフト）の PR／MR の割り当てが，本来の意味と反対になっていた。
2. **判定順序**。マージ済み PR／MR があるときは，Issue の open／closed より先に `delivered` と判定する必要がある。

## 2. 是正への対応内容

### 2.1 対応表の是正（割り当ての意味の反転）

| PR／MR の状態 | 是正前の割り当て | 是正後（正） | 意味 |
|---|---|---|---|
| ドラフト（draft） | `in-review` ❌ | **`working`** ✅ | 仕事は進行中。書きかけで，まだレビューを請う段階にない。 |
| オープン（非ドラフト） | `working` ❌ | **`in-review`** ✅ | 仕事はできあがって，レビューを待っている。 |

### 2.2 判定順序の是正（マージ済みを先に）

マージ済み PR／MR の判定を，Issue の open／closed 判定より**先**に移した。

- 是正前: Issue が closed → `detached`（PR／MR が merged でも `detached` になっていた）
- 是正後: PR／MR が merged → `delivered`（Issue が後で closed になっても `delivered`）

### 2.3 修正後の判定順序（`src/KittenKitten/Vcs/Domain/IssueSync.cs:145`）

```
1. PR／MR に merged がある            → delivered
2. Issue が closed                    → detached
3. PR／MR がない                      → published
4. PR／MR に closed がある            → returned
5. PR／MR に draft がある             → working
6. それ以外（open かつ非 draft）      → in-review
```

マージ済み > closed > draft > open の順に，強い方が勝つ（複数 PR／MR があるとき）。

## 3. 変更ファイル一覧

### 3.1 是正で変更したファイル（今回セッション）

| ファイル | 変更内容 |
|---|---|
| `src/KittenKitten/Vcs/Domain/IssueSync.cs` | `IssueBridgeStateRule.Decide` の判定順序と割り当てを是正。`IssueBridgeState` の各状態の doc コメントの意味も是正。 |
| `src/Cli/Program.cs` | `issue sync` のヘルプ文にある対応表の説明を是正（逆の説明になっていた）。 |
| `docs/ISSUE-BRIDGE_design.md` | 「## 4. 橋状態の対応表」を追記（§4.1 対応の注意点を含む）。 |
| `tests/MeOwVERsE.Tests.Domain/IssueSyncTests.cs` | 対応表の改正に応じたテストの期待値を是正。新規に ISSUE-BRIDGE-3/6b（マージ済みが Issue 状態より先）を追加。 |
| `tests/MeOwVERsE.Tests.Contract/IssueSyncContractTests.cs` | ドラフト→`working` に是正（ISSUE-BRIDGE-3/25）。 |
| `tests/MeOwVERsE.Tests.E2E/IssueSyncCliTests.cs` | 対応表の Theory の期待値を是正。新規に ISSUE-BRIDGE-3/3b（マージ済みが Issue 状態より先）を追加。 |
| `docs/instructions/ISSUE-BRIDGE-3_worker-report.md` | 本報告（前回セッションでは未作成）。 |

### 3.2 前回セッション（監査で実読済みの既存実装）

監査で実読済みの既存実装は**書き直していない**。以下のファイルは ISSUE-BRIDGE-3 の新規分として作業ツリーに揃っている状態のまま。

| ファイル | 状態 |
|---|---|
| `src/KittenKitten/Vcs/Domain/IssueSync.cs` | 新規（今回セッションで判定規則のみ是正） |
| `src/KittenKitten/Vcs/Application/IssueSyncService.cs` | 新規（今回セッションでは**無変更**） |
| `src/KittenKitten/Vcs/Infrastructure/CliIssueStateReader.cs` | 新規（今回セッションでは**無変更**） |
| `src/KittenKitten/Vcs/Application/DependencyInjection.cs` | 変更（DI 登録。今回セッションでは無変更） |
| `src/KittenKitten/Vcs/MeOwVERsE.KittenKitten.Vcs.csproj` | 変更（`System.Text.Json` 参照の追加。今回セッションでは無変更） |
| `src/Cli/Program.cs` | 変更（`issue sync` 動詞の追加。今回セッションではヘルプ文の是正のみ） |
| `tests/MeOwVERsE.Tests.Domain/IssueSyncTests.cs` | 新規（対応表の改正のみ） |
| `tests/MeOwVERsE.Tests.Contract/IssueSyncContractTests.cs` | 新規（対応表の改正のみ） |
| `tests/MeOwVERsE.Tests.E2E/IssueSyncCliTests.cs` | 新規（対応表の改正のみ） |

### 3.3 変更していないもの

- スキーマ: **v29 のまま**（変更なし）。移行の追加・削除はない。
- 実際の GitHub／GitLab への接続: **なし**。検証は CLI スタブと一時 DB のみ。
- インストール済みの `kk` の利用: **なし**。
- 他プロジェクトの実 DB の読み書き: **なし**。テストは一時ディレクトリの一時 DB のみ。
- Devin への接触: **なし**。
- 既存の実装（`IssueSyncService.cs`／`CliIssueStateReader.cs`）の書き直し: **なし**。

## 4. テスト結果（実測）

すべて `dotnet test` / `dotnet run` による実測値。環境変数は `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US` を付した。

| スイート | 是正前 | **是正後（今回）** | 差 | 結果 |
|---|---|---|---|---|
| `tests/MeOwVERsE.Tests.Domain` | 754 | **755** | +1 | **755/755 成功**（0 失敗・0 スキップ） |
| `tests/MeOwVERsE.Tests.Contract` | 523 | **523** | ±0 | **523/523 成功**（0 失敗・0 スキップ） |
| `tests/MeOwVERsE.Tests.E2E` | 446 | **447** | +1 | **447/447 成功**（0 失敗・0 スキップ） |
| 適合 `--self-test` | 515 | **515** | **±0（不変）** | **515/515 成功**（0 失敗） |

- 差の +1 は，マージ済みが Issue 状態より先に `delivered` になることを確認する新規テスト（Domain の ISSUE-BRIDGE-3/6b と E2E の ISSUE-BRIDGE-3/3b）によるものである。
- **self-test は 515/515 で不変**。フィクスチャ（`tests/conformance/v1/`）と `manifest.json` は**無変更**。
- ビルド警告は既存のもの（`ManualDisposalTests.cs` の xUnit2029／xUnit2031、`CorrectionCliTests.cs` の xUnit1031）で、今回の変更に由来する新規警告はない。

### 4.1 実行コマンド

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

## 5. 対応表の設計メモへの追記

`docs/ISSUE-BRIDGE_design.md` に「## 4. 橋状態の対応表」を追記した。§4.1 として対応の注意点も記す。

- 判定は**上から順に**書かれ、最初に該当した行が勝つ。
- 「ドラフトは `working`／ドラフトでない open は `in-review`」を明記し、両者が逆の意味になってはならないことを注意書きに書いた。
- 「マージ済み → `delivered` は Issue が closed → `detached` より先」を明記した。
- `unpublished` は表の外の別扱い（`bridge_issue` 参照がないとき。ホストには問い合わせない）であることを明記した。

**注記（未決事項ではないが、記録しておく）**: `docs/ISSUE-BRIDGE_design.md` の本文は、当初コミット `87a1850` の時点で既に `...[truncated 5124 chars]` という切り詰めマークとともに登録されていた（§3-1／§3-3／§4 の実体がリポジトリ内に存在しない）。本セッションで追記した §4 は，是正指示の確定対応表をそのまま写成したものであり、切り詰めで失われた §4 の復元ではない。切り詰めは本チケットの範囲外であり、原始コミットには手を入れていない。

## 6. 受け入れ条件への対応

| 受け入れ条件 | 対応 | 結果 |
|---|---|---|
| PR の状態ごとに橋状態が対応表どおりに判定される | `IssueBridgeStateRule.Decide` を対応表どおりに改正。Domain／Contract／E2E の3層で検査。 | ✅ |
| staging の2ファイルが期待どおりに書ける | `issue-sync.json`（上書き）と `issue-sync-log.jsonl`（追記）は既存実装のまま。Domain 9/12・E2E 1/4 で検査。 | ✅ |
| `--all` で bridge_issue を持つ全チケットを一巡できる | `SyncAllAsync` は既存実装のまま。Domain 14・E2E 5 で検査。 | ✅ |
| 1件の取得失敗が全体を止めず、理由つきでログに残る | 既存実装のまま。Domain 13/14・E2E 5/9 で検査。 | ✅ |
| sync を2回続けて実行してもスナップショットは最新、ログは2行 | 既存実装のまま。Domain 12・E2E 4 で検査。 | ✅ |
| kk チケットの状態は変更しない | 既存実装のまま。Domain 15・E2E 6 で検査。 | ✅ |
| 全スイート全緑 | Domain 755／Contract 523／E2E 447 すべて成功。 | ✅ |
| self-test 515/515（不変） | 515/515。フィクスチャ無変更。 | ✅ |
| 対象ファイルのみの変更 | 3.1／3.2 のとおり。他プロジェクトの実 DB・実ホスト・Devin には触れていない。 | ✅ |
| スキーマ v29 のまま | 変更なし。 | ✅ |

## 7. 未決事項

- **なし。** 是正指示の内容（2件）は対応表の追加・判定順序の是正・報告書の作成という3点で、進められる範囲をすべて完了した。
- 設計メモの本文が切り詰められている件（§5 の注記）は、本チケットの範囲外であり、元コミットには手を入れていない。切り詰めの復元が必要なら別途チケットを要する。

## 8. 監査者へ

- 本報告は前回セッションの未作成分を作成し、是正対応を記録したものである。
- コミットは行っていない（`ticket/MCT-0077` の作業ツリーに残っている）。
- 是正前の実装ではなく，是正後の状態が作業ツリーにある。`git diff` で確認願いたい。
