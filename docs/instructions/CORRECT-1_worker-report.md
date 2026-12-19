# CORRECT-1（設計）ワーカー報告 — MCT-0056

担当: 堂島圭介（設計と実装は堂島自身がやる、という boss の 2026-12-19 の裁定による）。

## 成果物

- `docs/CORRECT-1_design.md` — 是正指示の正式機能化の設計書。指示書の7項目（台帳表現／動詞の面／入口合成／計数／スキーマと v28 同梱／WHY-1・SUPERSEDE-1 との境界／実装分解と受け入れ条件案）を全て、推奨でなく決定として書いた。未決は残していない。

## 設計の要点

- 現行には既に種がある: `verdict reject --prompt` の是正文は `verdict_prompts` テーブルに保存され、spawn／resume で配送され、状態（pending／delivered／superseded）と消費規則（起動受理時に確定）まで実装済み（実測: WorkflowCommands.cs、SqliteVerdictPromptStore.cs）。
- 欠落は4点: (1) verdict の瞬間にしか登録できない、(2) pending は実質1件だけ、(3) 明示プロンプトが是正を黙って superseded にする、(4) 数えられるのは reject verdict の回数だけで是正の往復は数えられない。
- 決定: verdict_prompts を一般化した `corrections` テーブルを正本とし（v28 移行、EXTREF-1／GROUP-1 と同梱）、`kk correct` で verdict なしの是正も登録できるようにする。入口合成の節順を契約として固定し、pending な是正は全件・登録順に配送する。明示プロンプトで是正を捨てる現行規則は廃止する（入口の振る舞い変更として、実装着地時に CSCP へ連絡）。往復回数は delivered 件数と定義し、`kk show` に集計を出す。
- 実装は3チケットに分解した（IMPL-1: スキーマとストア、IMPL-2: kk correct と計数、IMPL-3: 入口合成）。各チケットの受け入れ条件案を設計書に書いた。

## 実測の根拠

- `src/Cli/Application/WorkflowCommands.cs`（Spawn の VerdictSection 合成、Resume の文脈 JSON と verdict_instruction、Verdict の ReadPrompt、消費の確定規則）
- `src/KittenKitten/Judgment/Infrastructure/SqliteVerdictPromptStore.cs`（verdict_prompts の列と状態、GetPending の SingleOrDefault、SupersedePending）
- `src/KittenKitten/Judgment/Application/JudgmentService.cs`（SubmitWithPrompt、EscalationWarning のイベント記録）
- `src/KittenKitten/Judgment/Domain/Verdict.cs`（RecordedVerdict の RejectCount、IVerdictLedger.GetRejectCount）
- `src/KittenKitten/Core/Infrastructure/SqliteTicketingDatabase.cs`（Migrations と verdict_prompts の CREATE 文）

## 範囲外の確認

- コード変更はしていない（設計のみ）。commit／push／merge は監査フロー側の段取りに従う。
- WHY-1／SUPERSEDE-1 自体の設計変更はしていない（境界の明記まで）。
- タワーへの波及設計はしていない。
