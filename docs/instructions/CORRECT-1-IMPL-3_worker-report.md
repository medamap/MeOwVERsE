# CORRECT-1-IMPL-3 ワーカー報告（MCT-0059）

実装担当: 堂島圭介（manual セッション）。設計の正本は `docs/CORRECT-1_design.md` の D-3（5.1〜5.5）。

## 実装内容

### Spawn の合成（WorkflowCommands.Spawn）
- 合成順を設計5.1の契約どおりに固定した: (1) ticket の InstructionRef、(2) 明示プロンプト（「# Operator instruction」節）、(3) pending な是正の全件を登録順に（見出しは「# Correction <連番> (id: <correction_id>, origin: verdict <verdict_id> | manual by <author>)」）、(4) 失敗経験の節、(5) 進捗 wind の節、(6) 言語の節、(7) staging の節。
- 旧規則「明示プロンプトがあれば保存済み是正は superseded として消費する」を廃止した（設計5.2）。明示プロンプトがあっても是正は必ず配送され、起動受理時に全件 delivered になる。
- 消費の確定は従来どおり起動受理時点。受理前に失敗した起動では pending のまま残る。

### Resume の文脈（WorkflowCommands.Resume）
- 文脈 JSON に `corrections` 配列（pending 全件、登録順、correction_id／source／author／prompt）を追加した。
- 互換のため `verdict_instruction`（最初の verdict 由来の是正があれば）も併記する（移行後1リリースの措置、設計5.5）。
- 消費は Spawn と同じく全件 delivered（明示指示の有無で変わらない）。

### supersede の経路（設計5.4）
1. verdict reject（プロンプト付き）: 従来の JudgmentService.ApplyPromptRules のまま（新しい verdict が pending 全件を supersede し、新しい是正を登録する）。
2. `kk correct --supersedes`: IMPL-2 で実装済み。
3. 終端での棚卸し: `WorkflowCommands.ClosePendingCorrections` を新設し、accept（WorkflowCommands.Accept の成功直後）と cancel（Program.cs の cancel ハンドラ、TicketCommandService.Cancel の成功直後）で pending を superseded として閉じるようにした。

## テスト
- 新規 E2E: CORRECT-1/12（pending 2件の spawn で登録順に両方現れ、両方 delivered になる）、CORRECT-1/13（accept で pending が superseded として閉じる）。
- 既存テストの契約追随: PROMPT-2/6 は廃止された規則の検証だったため、新規則（明示指示と保存済み是正の両方が配送され、是正は delivered になる。文脈 JSON の corrections 配列と verdict_instruction 併記を含む）へ書き換えた。WorkflowCliTests の wind 合成と
...[truncated 843 chars]