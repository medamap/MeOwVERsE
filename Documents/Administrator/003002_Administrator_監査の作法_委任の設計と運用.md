# 003002 委任の設計と運用

委任は「誰かが何でもしてよい」という会話上の気分ではなく、boss が発行する範囲と期限付きの記録です。途中で毎回承認を取り直す負担を減らすために使います。発行・取消は Active な人間 boss だけが行います。

範囲は正規化されたプロジェクトパス、任意のマイルストーン、許可操作の集合です。操作は `acceptance`、`force`、`push`、`merge`、`rollback` の5つに限ります。契約・課金・購入は入りません。日時期限かマイルストーン終了期限の少なくとも一つが必要です。両方を指定すると、どちらか先に条件が成立したところで使えなくなります。

```sh
kk --actor boss --json delegation grant --milestone DM7 --operations acceptance --expires '2026-11-30T18:00:00+09:00' --reason 'DM7の監査済みチケットの受理を、終了または指定日時まで任せる'
kk --actor auditor --json delegation list
kk --actor operator accept KKT-0123 --reason '最終監査Acceptと成果物を確認した' --auth DELEGATION-ID
kk --actor boss delegation revoke DELEGATION-ID
```

この例は受理だけを任せます。必要のない force や merge を一緒に付けない方が、後から何を任せたか読みやすくなります。実装上は受任者を指定するオプションはなく、範囲の合う委任 ID を Active な登録済み非 system Actor が使います。特定の一人にだけ技術的に束縛された権限だとは考えないでください。

実行時には、実行 Actor と発行 boss の Active 状態、プロジェクト、マイルストーン、操作、期限、取消を再検査します。期限ちょうどから無効です。範囲内の有効な同じ委任は何度でも使え、実行イベント等に委任 ID が残ります。一回限りの force 承認とは異なります。ContextFiles とボードにも有効な委任が表示されます。

受入条件が具体的で、結果をあとから検証でき、失敗時の対処も分かるときに委任します。費用が変わる判断、対象プロジェクトが曖昧な依頼、証拠のない受理には使いません。取消後は新しい行動を進めず、すでに確定した操作は履歴から確認します。取消が過去の操作を巻き戻すことはありません。

ロールバックには `rollback` と `force` の両範囲が必要です。対象マイルストーンのブランチで作業ツリーを clean にし、HEAD の祖先を指定します。失敗経験を高重要度 Memory とイベントに保存してから、Git restore と新しい commit で戻し、成功時にチケットを ready へ補償します。Git と DB は一体のトランザクションではなく、未終端 intent（実行する意思の先行記録）があれば実結果を調べてから復旧します。[運用手順](../../docs/operations.md#マイルストンのロールバック)に従い、繰り返し実行で隠さないでください。

根拠: [DelegationService](../../src/KittenKitten/Core/Application/DelegationService.cs)、[運用手順の委任](../../docs/operations.md#委任)。
