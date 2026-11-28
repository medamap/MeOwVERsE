# 002001 マイルストーンと所感

マイルストーンは、チケットを「何を完成させる期間か」で束ねる開発上の節目です。ID、名前、対象リポジトリ、戦略から決まるブランチ、状態を持ちます。設計書を作る MV と、開発作業の区切りを同じ番号だと思わないでください。

```sh
kk --actor auditor milestone create DM7 --name '監査画面の整備'
kk --actor auditor milestone assign DM7 --ticket KKT-0123
kk --actor auditor milestone note DM7 '受理済み3件。残る2件は実機確認待ち'
kk --actor auditor --json milestone tickets DM7
```

例は対象 DB・workspace・MewMew の設定済み環境です。[共通指定](999000_Administrator_Appendix_監査者向けコマンド・オプション詳細.md)を先に確認してください。作成にはブランチ戦略の定義が必要です。作成はマイルストーン情報を保存する操作で、それだけで Git ブランチを checkout するわけではありません。

進捗所感は、件数だけでは伝わらない現状を1〜2000文字で残す欄です。前後の空白を除いた本文、UTC の更新日時、記入者が保存されます。更新のたびにイベントも残るため、現状の欄が書き換わっても経過はたどれます。閉じたマイルストーンには更新できません。

基本の流れは次のとおりです。

```text
new → ready → in_progress → processed → in_review → accepted
登録   実行可能  作業中       報告済み     監査中       最終受理
```

`ready` は依存の解決などが必要です。`report` は報告と検証結果を保存して processed へ進め、`review` は一次確認を記録して in_review へ進めます。最終監査の accept は in_review にとどまり、最終受理で accepted になります。

| 例外の状態 | 人間から見た意味と次の扱い |
|---|---|
| rejected | 直す場所を示して差し戻し。保存済みセッションで再開できる |
| interrupted | 中断・再開待ち。実行記録を確認して再開する |
| on_hold | 理由付き保留。通常の解除では保存された保留前状態へ戻る |
| failed | 失敗という終端。受理済みの完了に数えない |
| cancelled | 取消という終端。受理済みの完了に数えない |

accepted／failed／cancelled には通常の出辺がありません。表は理解の入口で、任意の矢印を手動で選んでよいという意味ではありません。進捗の100%報告やマイルストーンの所感は、チケット状態を変更しません。

根拠: [GuidanceService](../../src/KittenKitten/Core/Application/GuidanceService.cs)、[状態機械](../../src/KittenKitten/Core/Domain/Ticketing.cs)、[運用手順](../../docs/operations.md)。
