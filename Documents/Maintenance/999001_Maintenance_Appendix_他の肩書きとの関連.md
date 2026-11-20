# 999001 他の肩書きとの関連

Maintenance の成果は、道具が起動することに加え、記録と現物の対応、戻せる範囲、再開の条件を説明できることです。別の役の業務判断を引き受けず、対象 ID と根拠を付けて渡します。

| 相手 | 受け取るもの | 保守が渡すもの |
|---|---|---|
| [Administrator／auditor](../Administrator/000000_Administrator_Index.md) | 診断所見、確定履歴への疑問、必要な証拠と復旧条件 | 原因、影響範囲、バックアップの時刻と版、復元試験、差分、不一致の現物、再診断と残る限界 |
| 人間 boss | 導入先、保守時間、許容する損失、ウィザード各段の判断 | 実行する配置と影響、選択肢、失われる更新、承認が必要な具体的内容 |
| [Operator](../Operator/000000_Operator_Index.md) | writer／worker の状態、intent・試行 ID、最後の確定操作、生存観測、警告 | 停止を要する対象、点検結果、安全に再開を判断する材料、再確認が要る実行。不在だけで結果成功とはしない |
| [Worker](../Worker/000000_Worker_Index.md) | 実行エラー、再現条件、成果物・DB の保存先、失敗時のログ | Operator とそろえた環境・版・配置、調査と復旧結果、保存すべき証拠。作業範囲変更は判断元へ戻す |

保守担当だからと verdict（監査判定）を出したり、accept（boss の最終受理）を代行したりしません。`--actor boss` は人間の承認を生成する機能ではありません。DB の状態・署名・events を SQL で黙って直す、アンカーを消して正常に見せる、ロック削除で起動を通すことも保守の権限には含めません。

実行復旧の reconcile／resolve には Operator と確認した証拠が必要です。費用・権限・外部公開、Git の push／merge、開発マイルストーンの rollback も通常の点検からはみ出す判断です。人間の意思や有効な委任の確認を省きません。

引き継ぐ記録には、対象 DB・workspace・MewMew の絶対パス、CLI の版とコミット／checksum、時刻、停止対象、元の所見、実行コマンド、成功した範囲、失敗と未確認事項、次に判断する人をそろえます。保全できなかったものも明記すると、復旧の期待を誤らせずに済みます。

根拠: [運用手順](../../docs/operations.md)、[Administrator の役割](../Administrator/001001_Administrator_MeOwVERsEとは_役割の階層.md)、[Operator の関係](../Operator/999001_Operator_Appendix_他の肩書きとの関連.md)、[Worker の関係](../Worker/999001_Worker_Appendix_他の肩書きとの関連.md)。
