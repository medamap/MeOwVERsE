# 002000 報告を受理まで運ぶ

M1 の最初の目標は、小さくても一周を終えることだった。登録して、起動して、報告を受け取り、一次確認と最終監査を経て受理する。棚卸し TEM-0005 を、その一周の窓にしよう。

オペレーターは指示パッケージを読み、準備を整える。以下は現行 CLI で場面を再構成した入力だ。PROMPT には prompt が返すパッケージ全文、MODEL には認証済み probe で確認したモデルを入れる。

```sh
kk --actor operator prompt TEM-0005
kk --actor operator ready TEM-0005
kk --actor worker --json spawn TEM-0005 --model "$MODEL" --sandbox workspace-write --prompt "$PROMPT"
```

起動時には外部セッション ID と作業開始時の基準が記録される。戻ってきた報告には、数えた範囲、実行した検証、失敗した試行も残っていた。ワーカーが報告本文と claims を提出する形はこうだ。

```sh
kk --actor worker --json report TEM-0005 --file "$REPORT" --claims "$CLAIMS"
kk --actor operator --json show TEM-0005
```

report で processed になっても終わりではない。オペレーターは検証の完了と中身を読み、一次確認を行う。現行の最終監査では、さらに最新の handoff を生成・読了・確認してから verdict を出す。その具体的な場面は003003節で見る。

```sh
kk --actor operator review TEM-0005 --model "$REVIEW_MODEL" --session "$REVIEW_SESSION" --reason "$REVIEW_REASON"
kk --actor auditor verdict TEM-0005 --result accept --reason "$AUDIT_REASON" --model "$AUDIT_MODEL" --session "$AUDIT_SESSION"
```

verdict の accept は監査意見であり、まだ in_review のまま。権限のある受理担当が最後の accept を行って accepted になる。ここでは人間の承認文も委任 ID も補わない。

Muse の実監査は、指示にあった「src 以下の vcxproj」という前提まで訂正した。その場所には0件、実在する場所は vc++2017 だった。報告が期待と違っても、現物が正しければ指示側を直す。一周を通したことで、誰の思い込みも監査の外には置かない仕組みが見えてきた。

[総目次](000000_Example_Index.md)
