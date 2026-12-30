# CORRECT-1-IMPL-1: スキーマ v28 と corrections ストア — 指示書

設計の正本は repo の `docs/CORRECT-1_design.md`（MCT-0056）。本チケットは設計の決定 D-1／D-5 の実装である。実装担当は堂島圭介（boss の 2026-12-19 の裁定）。

## 範囲

1. スキーマ v27 → v28 の移行を `SqliteTicketingDatabase.Migrations` に1段追加する。内容: `corrections` テーブルの新設（設計書3章の定義どおり）、`verdict_prompts` の既存行の移し替え（correction_id = 元の verdict_id、source='verdict'、author は verdicts 台帳の当該 verdict の actor、state／delivered_session_id／日時はそのまま）、`verdict_prompts` の廃止。
2. ドメインに `Correction` レコードと `ICorrectionStore`／`SqliteCorrectionStore` を新設する（登録、pending の取得（登録順）、チケット単位の一覧、状態別の件数、MarkConsumed、SupersedePending、SupersedeOne）。
3. `JudgmentService.SubmitWithPrompt` と `WorkflowCommands` の verdict prompt 経路を corrections へ付け替える。`IVerdictPromptStore`／`SqliteVerdictPromptStore` は廃止する。**このチケットでは振る舞いを現行と同一に保つ**（配送は pending 1件のまま、明示プロンプトの supersede 規則も現行どおり。複数配送と規則変更は IMPL-3）。

## v28 同梱の制約

- 移行は EXTREF-1／GROUP-1 と同じ v28 バッチに同梱する段取り（設計 D-5）。着手時点で両者の実装チケットの状態を確認し、移行段が二重にならないよう合わせること。合流時は CSCP へ連絡する（スキーマ変更の通知規則）。

## 受け入れ条件（機械判定）

1. v27 のフィクスチャ DB（verdict_prompts に pending／delivered／superseded の行を含む）を v28 へ移行し、行数・状態・delivered_session_id・author が保たれる（移行テスト）。
2. `verdict reject --prompt` → spawn での配送 → delivered 記録の一連が現行と同じ結果になる（既存テストの期待値を変えない）。
3. C# スイート3種（Domain／Contract／E2E）が全件合格。

## 作業規則

- 1チケット1コミット。対象ファイルは明示して add する（git add -A 禁止）。
- commit の前に CSCP へ「ちょっとまって」を送る。合流・push は監査フローに従う。
- ワーカー報告を `docs/instructions/CORRECT-1-IMPL-1_worker-report.md` に書くこと（堂島自身の実装でも報告は残す）。
