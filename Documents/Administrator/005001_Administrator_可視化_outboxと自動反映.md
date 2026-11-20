# 005001 outboxと自動反映

outbox は、CLI 操作後に snapshot を指定場所へ自動出力する設定です。人間が毎回書出しを頼む手間を減らします。ネットワークへのアップロードや、閲覧画面への直接配送までは行いません。

```sh
kk --actor boss project outbox /work/viewer/project.json
kk --actor auditor project outbox
kk --actor boss project outbox off
```

保存先の設定・解除は Active な人間 boss だけが行い、表示は Active な登録済み非 system Actor が使えます。未設定時は `not set` です。相対パスは workspace 基準、親ディレクトリは既存・書込み可能で、datastore と MewMew の外を選びます。

設定直後は、イベントを追加しなくても形式2の初回出力を試みます。同じパスを設定し直しても出力を試みるため、消えたファイルを作り直せます。ただし同じ watermark の既存ファイルは保持します。表示・解除は初回出力を要求しません。解除後も最後のファイルは残ります。

その後の CLI は dispatch 前（通常起動処理より前）の watermark と、成功後の watermark を比べます。増えていれば形式2を書き出します。登録、状態変更、進捗、判定、受理のイベントが反映契機です。イベントが増えない読取り操作では、通常はファイル内容も更新時刻も変えません。引数の不正や失敗コマンドは出力せず、snapshot 自身はこの仕組みの対象外で指定した出力先だけに書きます。

保存先が書込み不能だった場合でも、本来の操作結果と終了コードは維持します。stderr にパスと失敗を示す警告が1行出て、JSON stdout は元の結果のままです。初回出力に失敗しても設定は残ります。次にイベントを増やす成功 CLI が再試行するか、同じ保存先を設定し直すことで再試行できます。読むだけのコマンドを何度動かしても通常の再試行にはなりません。

ビューアー側の連携担当は、outbox ファイルまたは親ディレクトリの変更を watcher（ファイル変更監視）で検出し、完成した JSON を読み込む形にします。rename による置換を拾える監視が必要です。配送処理の実装と権限は別途用意します。Nyajesty Host／パネル経由の変更には現在この自動出力フックがなく、後続の CLI 出力が永続化済み変更を含めて反映します。

根拠: [outbox の運用](../../docs/operations.md#automatic-snapshot-outbox-cli-only)、[SnapshotOutbox](../../src/Cli/Infrastructure/SnapshotOutbox.cs)、[CLI](../../src/Cli/Program.cs)。
