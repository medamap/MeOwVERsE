# 002003 レポートと引き継ぎ

worker のレポートを受け取ったら、まず対象と指示が合うかを読みます。変更内容、実行コマンドと終了コード、証拠の場所、実測値、失敗、未検証事項、残課題と再開点をそろえます。「テスト済み」だけでは監査者が同じ確認をできません。作業したブランチや実 model・session も一緒に渡します。

claims は報告の主張を機械検証できる形にしたものです。次は workspace の `evidence/build.txt` の存在を主張する最小例で、ビルド成功まで主張するものではありません。実際の証拠へ置き換えて claims.json に保存します。

```json
[
  {"kind":"file_exists","path":"evidence/build.txt","expected":true}
]
```

```sh
kk --actor worker --json report KKT-0123 --file /work/results/report.md --claims /work/results/claims.json
```

CLI は本文を MewMew の `Reports/<ticket>/<生成ID>.md` へコピーし、本文と claims、検証を保存して processed へ進めます。`--claims` 省略は空配列です。空だからすべて検証できたとは言えません。検証が完了することと一致することも違います。各 `verifications` と `verified` を読み、不一致はそのまま監査へ見せます。

```sh
kk --actor operator --json show KKT-0123
kk --actor operator --json review KKT-0123 --model actual-review-model --session actual-review-session --reason '指示・差分・証拠と検証結果を確認した具体的な根拠'
```

review は最新報告の検証完了を要求し、Stage1 Accept を記録して processed から in_review へ進めます。CLI に Stage1 reject を選ぶオプションはありません。未確認のまま一次確認済みにせず、不足を明記して担当や auditor に戻します。既定の model=human や自動生成 session で AI の実行実績を置き換えず、実値を明示します。

report/review は確定後に自動アーカイブを試みます。`archive_warning` があっても元の操作は成功している場合があります。元の report/review を繰り返さず、警告の token と files による再保全を Maintenance と相談します。claims の参照先や任意成果物すべてが自動収集されるわけではありません。

一次確認後に最終監査向け handoff を生成します。出力先は未存在のディレクトリを選び、実在する指示書と参照アーカイブを用意します。

```sh
kk --actor operator handoff KKT-0123 --output /work/handoff/KKT-0123-audit-01
```

auditor へ、そのディレクトリ、報告・差分・証拠への参照、判定してほしい点、残る不一致を渡します。読む対象は handoff.md、manifest.json、全6文脈、instruction.md、archive-reference.txt と参照先です。全6文脈とは目的・状態・決定・未解決・次の行動・記憶をまとめた ContextFiles です。

次の操作は受け取った auditor 自身が実際に読んで行います。Operator が他人の読了を代筆する手順ではありません。

```sh
kk --actor auditor handoff-confirm /work/handoff/KKT-0123-audit-01 --session actual-audit-session --summary '自分で読んだ目的、原則、確認対象、再開点'
kk --actor auditor --json handoff-status /work/handoff/KKT-0123-audit-01 --session actual-audit-session
```

`confirmed` と `audit_ready` を確認します。新しい報告・指示・判定・状態変更等やプロジェクトの手動操作によって stale（古い状態）になれば再生成・読了・確認が必要です。同じ Actor でも別 session の確認は流用できません。最終判定と受理は [Administrator 巻](../Administrator/003000_Administrator_監査の作法_verdictとhandoffゲート.md)へ渡します。

監査しやすい報告は「何を調べたか」と「まだ調べていないか」を同じ精度で書きます。監査しにくい報告は、期待値だけを書き、実測や証拠を省き、不一致を成功に言い換えます。

根拠: [運用手順](../../docs/operations.md)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[MV5](../../docs/MeOwVERsE_MV5_プロトコル設計.md)、[Administrator の実測主義](../Administrator/003001_Administrator_監査の作法_実測主義.md)。
