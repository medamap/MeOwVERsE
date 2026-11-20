# 999001 他の肩書きとの関連

Operator の仕事は、作業を次の席で判断できる形へ運ぶことです。受け渡しを「終わりました」の一言で済ませず、対象 ID と根拠を付けます。

| 相手 | 受け取るもの | 返すもの・相談する場面 |
|---|---|---|
| Administrator／auditor | 目的、承認済み指示、完了条件、制約、監査の指摘 | 実 worker・model・session、差分、報告・検証、Stage1 結果、最新 handoff。条件不足・矛盾は着手前に相談します。 |
| 人間 boss | 承認・範囲と期限のある委任、費用や権限に関する判断 | 利用枠不足、追加費用、権限変更、最終受理が必要な材料。Actor の名乗りで承認を代替しません。 |
| Worker | 進捗、成果物、実測証拠、失敗、再開点 | 確定指示、対象 workspace／ブランチ、制約、許可モデル、報告方法。依頼範囲の変更は auditor とそろえます。 |
| Maintenance | 設定や保存先の情報、復旧後の観測と残る制約 | 不確定な intent、worker 生存の観測、エラー DTO、欠落履歴、保全警告。ロック削除や履歴修正を独断でしません。 |

Stage1 を済ませても Operator が最終監査者に変わるわけではありません。最終判定の Accept と boss の受理も別です。実装に委任経路がある場合でも、今回の範囲・操作・期限に有効かを確かめます。merge/push は通常の引き継ぎに含めません。

交代時は、対象チケットの状態、未解決事項、最後の確定操作、会話本体と試行、証拠、次の一手を渡します。最終監査を受け取る担当は、handoff の読了確認を本人の Actor／session で行います。

[Administrator 巻](../Administrator/000000_Administrator_Index.md)、[Worker 巻](../Worker/000000_Worker_Index.md)、[Maintenance 巻](../Maintenance/000000_Maintenance_Index.md)。後二巻は予定配置です。

根拠: [運用手順](../../docs/operations.md)、[Administrator の他の肩書きとの関連](../Administrator/999001_Administrator_Appendix_他の肩書きとの関連.md)、[MV6](../../docs/MeOwVERsE_MV6_Nyajesty機能定義.md)。
