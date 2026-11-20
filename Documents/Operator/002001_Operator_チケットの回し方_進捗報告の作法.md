# 002001 進捗報告の作法

進捗は「いま何が進み、どこで助けが要るか」を伝える短い記録です。完了率は worker の自己申告で、システムは正しさを検証しません。100%でも accepted にはならず、値が下がることも許されます。

```sh
kk --actor operator project wind breeze
kk --actor worker progress KKT-0123 --percent 42 --note '[42%] 設定画面の描画を修正中。保存後の再表示は未確認'
```

wind は報告の風量です。プロジェクト既定は未設定なら calm（無風）で、進捗指示を追加しません。breeze（温風）は今作っているものを一行で伝え、gout（痛風）は問題、所感、現在の状態も含めるよう促します。spawn の `--progress-wind` はその実行だけの上書きで、プロジェクト設定を変えません。タイマーで worker に報告を強制する仕組みではありません。

worker は自分で規模を見て、小なら50%ごと又は完了時、中なら25%ごと、大なら10%又は5%ごとの目安を使います。「作業中」だけより、「一覧取得は完了、空データ時の表示を確認中」のほうが、残りと詰まりが伝わります。gout でも感想だけで埋めず、次に確かめることを添えます。

`progress` は in_progress のチケットだけに使えます。`--percent` は0〜100の整数、`--note` は空白だけではない1〜500文字が必須です。Active な登録済み非 system Actor が報告でき、担当者と同一であることや boss 権限は必須ではありません。代わりに記録するなら観測と本人の申告を区別してください。完了報告は `report` で processed に進める前に送ります。

画面への道筋は「progress を DB に記録 → snapshot（画面用の読み取りデータ）へ出力 → ビューアーが読む」です。format 2 には `latest_progress: {percent, note, at, by}` と timeline が入ります。Operator は次のように手動出力できます。

```sh
kk snapshot --out /work/viewer/snapshot.json
kk --actor operator project outbox
```

出力先の親ディレクトリは先に用意し、datastore と MewMew の外にします。snapshot 自体には Actor 指定は必須ではありません。outbox は自動出力先で、設定・解除には人間 boss の操作が必要です。[設定方法は Administrator 巻](../Administrator/005001_Administrator_可視化_outboxと自動反映.md)を参照します。

outbox 設定済みなら、成功した CLI がイベントの目印（watermark）を進めた後に自動出力します。設定時には初回出力を試みます。読み取りだけの CLI や失敗した CLI は通常更新しません。出力失敗は stderr の警告になり、元の操作結果と終了コードは保たれます。DB に報告が残っていても画面が古い場合があるため、表示だけで worker の停止を決めないでください。

次にイベントを進める成功 CLI、又は boss による同じ出力先の再設定で再試行できます。ファイル監視は原子的な置換も見られるよう親ディレクトリの監視を考えます。Host／パネル経由の変更にはこの CLI 自動出力フックがなく、後の CLI 出力へ取り込まれます。

根拠: [運用手順の進捗](../../docs/operations.md#in-flight-progress-calm-breeze-gout)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[SnapshotOutbox](../../src/Cli/Infrastructure/SnapshotOutbox.cs)、[Administrator の wind](../Administrator/005002_Administrator_可視化_進捗windと言語の自動判定.md)。
