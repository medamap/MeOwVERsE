# 001000 立ち位置

Operator（オペレーター）は実行管理の席です。auditor（最終監査者）から目的と条件の定まった指示を受け、worker（作業担当）が迷わず着手できる形にし、実行の経過と証拠を監査へ戻します。人間でも AI でも担えますが、役名を名乗ることと boss の権限を持つことは別です。

たとえば「表示の不具合を直す」という依頼なら、Operator は対象チケット、指示書、依存、担当、実行モデル、作業場所を確認します。前提が足りなければ auditor に質問し、整っていれば ready にして担当 worker を起動します。どの修正なら受理するかを勝手に緩めることはしません。

| 席 | 決めること・返すもの |
|---|---|
| 人間 boss | 目的、承認、委任、最終受理を判断します。 |
| auditor | 指示と証拠を照合し、最終監査の意見を記録します。 |
| Operator | 指示の実行準備、担当への投入、進捗確認、一次確認、引き継ぎを担います。 |
| Worker | 指示された範囲で作業し、実測した結果と限界を報告します。 |

Operator の一次確認 `review` は Stage 1（最初の報告確認）です。最終監査の `verdict`、最終受理の `accept` とは別です。通常は `new → ready → in_progress → processed → in_review → accepted` と進みますが、worker の正常終了だけでは processed になりません。報告を登録してから一次確認へ進めます。最終監査が Accept でも、最終受理までは in_review です。

指示提案を経由する運用では、boss が承認し Registered（登録済み）になった提案だけを対象とします。JSON アダプターの `generate_prompt` で承認日時・指示書参照・文脈スタンプを含む本文を受け取ります。CLI の `prompt` はチケットの指示を組み立てる別の入口で、承認を作る操作ではありません。

止めて相談する目安は具体的に持ちます。目的や完了条件が曖昧なら auditor、追加費用や権限の変更なら boss、履歴や保存物の不整合なら Maintenance に状況と証拠を渡します。認証、quota（利用枠）、モデル、sandbox の問題を別モデルや強制遷移で見えなくしないでください。

この席の通常手順に merge・push は含めません。実装には承認・委任付きの VCS（版管理）操作がありますが、Operator という肩書きだけで実行する権限にはなりません。今回の指示が禁止している場合は、その禁止に従います。

根拠: [運用手順](../../docs/operations.md)、[Administrator の役割の階層](../Administrator/001001_Administrator_MeOwVERsEとは_役割の階層.md)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[MV6](../../docs/MeOwVERsE_MV6_Nyajesty機能定義.md)。
