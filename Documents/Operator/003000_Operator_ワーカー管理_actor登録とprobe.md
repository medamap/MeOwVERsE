# 003000 actor登録とprobe

Actor は「誰が操作し、誰が仕事をするか」の登録単位です。human は人間、manual は手動担当、cli は外部 CLI の worker、api は API 呼び出しの worker です。system は自動イベント用で、通常の担当や判定主体には使いません。Operator という役名と ActorKind は別で、manual の Operator を登録しても worker CLI の代わりにはなりません。

登録と probe（利用環境の確認）は人間 boss の権限です。Operator は必要な担当・用途を伝え、返された登録と診断を確認します。以下は boss が行う例です。

```sh
kk --actor boss actor register worker --kind cli --cli codex --display-name '表示修正担当'
kk --actor boss --json actor probe worker
kk --actor operator --json actor list
```

cli/api は登録時 Disabled（無効）です。認証成功かつ error なしの probe が保存されると Active（有効）へ進めます。human/manual はこの CLI の登録経路では表示名を持つ Active で作られます。`--display-name` の省略時は ID を表示名にします。初期化でプロジェクトへ引き継ぐのは boss だけなので、他の Actor はプロジェクト側でも登録が必要です。

`probe worker` と `actor probe worker` は同じ経路です。終了コード0だけで利用可能とは判断しません。診断を取得できた場合は失敗診断でも0になるため、`is_authenticated` と `error`、snapshot のモデルを読みます。`actor list` は状態・種別と認証済み probe の有無を示しますが、モデル一覧を返す操作ではありません。probe 応答を保管します。

Codex の probe は版、ログイン状態、モデルカタログを読みます。OpenCode は provider の認証登録とモデル一覧等を読みます。OpenCode の認証登録はキーが有効か、推論権限があるかまで実証しません。API も推論を行わずモデル取得等で判定します。いずれも実際の仕事の成功、残り利用枠、成果物の正しさを保証する検査ではありません。

CLI の種別名が定義されていることと、その種別の実行アダプターが利用できることは別です。この枝の構成には Codex、OpenCode、Fake と OpenAI-compatible の経路があります。Fake は契約検証用です。未対応種別を登録しただけで起動できるとは書き換えないでください。

API の endpoint 指定、top-level タグ、最大並列数、boss 指定等はこの `actor register` のオプションではありません。必要なら [API worker](003001_Operator_ワーカー管理_APIワーカー.md) や Administrator／Maintenance のサービス API 設定へ引き継ぎます。

根拠: [CLI 定義](../../src/Cli/Program.cs)、[Actor](../../src/KittenKitten/Registry/Domain/Actor.cs)、[WorkerAdapterResolver](../../src/KittenKitten/AgentDispatch/Infrastructure/WorkerAdapterResolver.cs)、[運用手順](../../docs/operations.md)。
