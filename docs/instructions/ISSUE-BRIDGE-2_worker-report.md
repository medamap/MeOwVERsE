# ISSUE-BRIDGE-2 ワーカー報告（監査者代筆）

> この報告は、ワーカー（MiniMax）が実装とテスト作成を終えた所でターンを終了し、報告ファイルを作成しなかったため、監査者（堂島圭介）が実測に基づいて代筆した。実装の内容と数値は全て監査者の実測による。

チケット: MCT-0076 ISSUE-BRIDGE-2: kk issue publish（チケットから Issue を発行する）
ワーカー: MiniMax（MiniMax-M3、1セッション、2026-12-24 17:2x〜17:40）

## 変更ファイル

新規:
- `src/KittenKitten/Vcs/Domain/IssueBridge.cs` — 発行リクエスト／結果／成果のレコード、IIssuePublisher、マーカー生成（`<!-- kk: ticket=<id> project=<project-id> -->`、本文は指示書＋マーカー）。
- `src/KittenKitten/Vcs/Application/IssueBridgeService.cs` — 冪等確認（同一 host＋repo の bridge_issue があれば発行せず既存を返す）→ 指示書の読み取り → 発行 → 成功後にだけ external_refs へ登録。チケットの状態は変更しない。
- `src/KittenKitten/Vcs/Infrastructure/CliIssuePublisher.cs` — `gh issue create --body`／`glab issue create --description --yes` を引数リストで実行（シェルを介さない）。repo／assignee の先頭 `-` を拒否。60秒タイムアウト、非ゼロ終了は理由つき例外。出力の最後の URL から番号を取る（GitLab の `/-/issues/N` 形式にも対応）。
- テスト: `tests/MeOwVERsE.Tests.Domain/IssueBridgeTests.cs`、`tests/MeOwVERsE.Tests.Contract/IssueBridgeContractTests.cs`、`tests/MeOwVERsE.Tests.E2E/IssuePublishCliTests.cs`（CLI スタブ＋一時 DB での発行→登録→show の往復、冪等、CLI 失敗時に記録が残らないこと）。

変更:
- `src/Cli/Program.cs` — `issue publish <ticket> --host --repo [--assign]` 動詞とヘルプ文。マーカーの project はルートマーカー → 指定プロジェクト → 接頭辞の順で解決。
- `src/Cli/Infrastructure/ProjectRootIdentity.cs` — ルートマーカーから project id を読む `ProjectIdOf` を追加。
- `src/KittenKitten/Vcs/Application/DependencyInjection.cs` — IIssuePublisher と IssueBridgeService の登録。
- `src/KittenKitten/Vcs/MeOwVERsE.KittenKitten.Vcs.csproj` — Domain テストへの InternalsVisibleTo（Parse の単体テスト用）。

スキーマ変更なし（v29 のまま）。

## テスト結果（監査者の再実行、2026-12-24）

- Domain: 738/738 全緑（ISSUE-BRIDGE-2 前は 729、+9）
- Contract: 513/513 全緑（同 511、+2）
- E2E: 434/434 全緑（同 425、+9。CLI スタブでの発行往復・冪等・失敗時無記録を含む）

## 未決事項

- **Devin の反応の付け方と課金ガードの確認（実地確認）は、このチケットの実装とは別に監査者が実施した**。結果の正本は `docs/instructions/ISSUE-BRIDGE-2_field-check.md`。要旨: GitHub Issue から Devin は素では起動しない（公式ドキュメント明記：組み込み起動は PR コメント先頭の `/devin` のみ、Issue コメントは無視、App は assignee になれない）。正しい手順は app.devin.ai でリポジトリごとに Automation を作ること。boss の Automation 作成待ちで、作成後に Issue #1 で起動と消費を実測する。クレジット消費はここまで $0。
- 設計メモ `docs/ISSUE-BRIDGE_design.md` の「割り当て／メンションで Devin が反応する」という前提は、上記の Automation 前提に訂正が必要（監査で注記する）。
