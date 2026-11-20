# 999001 他の肩書きとの関連

Worker は一人で閉じた仕事ではありません。判断を受け取り、実物を確かめ、次の席が判断できる材料を返します。人間でも AI でも、肩書きを変えて自分の作業を受理する運用にはしません。

| 相手 | 受け取るもの | 返すもの |
|---|---|---|
| Operator | 対象チケット、承認済み指示と参照、担当 Actor、モデル・セッション、作業場所、進捗と報告の条件。 | 進捗、差分、実測ログ、指定先の報告、claims と検証結果、未確認事項、再開点。 |
| Administrator 側の auditor | 指示の根拠、受入条件、差し戻し理由。通常の実行調整は Operator を通します。 | 指示と変更と証拠の対応、逸脱の理由、確認できた範囲と限界。自分で最終判定を書きません。 |
| 人間 boss | 目的・承認・範囲に関する正式な判断。 | 成果と残る判断材料。最終受理や支出を代わって決めません。 |
| Maintenance | Operator と調整した保全・復旧の前提や調査結果。 | 警告、実行の来歴、対象ファイルと DB の情報。証拠を消す修復は自己判断で行いません。 |

Operator の一次確認が済むと、最終監査へ handoff（引き継ぎパッケージ）を渡します。Worker は差分と証拠をそろえることで、その確認を助けます。他人が読んだことを代筆したり、他人のモデル・セッションを名乗ったりしません。

[Operator 巻](../Operator/000000_Operator_Index.md)では投入・再開・一次確認を、[Administrator 巻](../Administrator/000000_Administrator_Index.md)では承認・監査・最終受理を学べます。[Maintenance 巻](../Maintenance/000000_Maintenance_Index.md)では保全・復旧を学べます。

根拠: [運用手順](../../docs/operations.md)、[MV6 の引き継ぎ支援](../../docs/MeOwVERsE_MV6_Nyajesty機能定義.md)、[Operator の他の肩書きとの関連](../Operator/999001_Operator_Appendix_他の肩書きとの関連.md)。
