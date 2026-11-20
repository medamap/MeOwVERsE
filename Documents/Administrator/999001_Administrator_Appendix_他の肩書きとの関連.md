# 999001 他の肩書きとの関連

Administrator の仕事は、目的と受入条件を定め、渡せる指示にし、戻ってきた証拠から判断することです。人間への確認は、何を決めてもらうか、判断材料はどれか、まだ不明な点は何かをそろえて渡します。

| 相手 | 渡すもの | 戻ってきたときに見るもの |
|---|---|---|
| [Operator 巻](../Operator/000000_Operator_Index.md) | 承認済み指示、対象チケット、担当と許可範囲 | 実行 Actor・モデル・セッション、終了理由、一次確認、保存済み証拠 |
| [Worker 巻](../Worker/000000_Worker_Index.md) | Operator を通した指示・受入条件・関連資料 | 作業成果、報告、claims、制約、必要な進捗 |
| [Maintenance 巻](../Maintenance/000000_Maintenance_Index.md) | Doctor 所見、影響する DB／ファイル、実行履歴 | 原因、復旧の根拠、整合バックアップ、再診断結果 |

これらのリンクは巻の予定配置です。本巻作成時点では未作成で、現在開けないことがあります。存在するものとして手順を補って読まないでください。

Worker の起動・再開や外部実行の復旧判断は、Operator の記録を通して確認します。DB・ZIP の保全や復元、アンカー異常の調査は Maintenance と連携します。最終監査の判定は Administrator が根拠を持って残し、最終受理の権限は boss から出ます。

引き継ぐときは「続きをお願い」で済ませず、最新 handoff と Actor／session の確認を用意します。別担当の読了を同じ ID の別セッションに流用しません。

根拠: [役割と運用](../../docs/operations.md)、[Nyajesty 機能定義](../../docs/MeOwVERsE_MV6_Nyajesty機能定義.md)。
