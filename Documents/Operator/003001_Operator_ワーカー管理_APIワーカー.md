# 003001 APIワーカー

API worker は OpenAI-compatible（OpenAI 互換形式）の HTTP サービスへテキストを送り、返答を得る担当です。ローカル CLI を起動する担当とは違い、作業ディレクトリを渡してもファイルの読み書きはできません。この巻は本枝の実装を説明するもので、特定サービスの現在の対応状況を保証するものではありません。

設定担当は RegistryService のサービス API で ActorKind.Api、CliKind.OpenAiCompatible と endpoint JSON の参照を登録します。参照は Actor の ExecutablePath に保存され、絶対パス又は project DB の親ディレクトリからの相対パスです。`actor register` には参照パスを指定するオプションがありません。`--endpoint` や `--executable` を付ける手順は使えません。

endpoint JSON の一例です。これは設定ファイルの内容で、kk の引数ではありません。

```json
{
  "baseUri": "http://127.0.0.1:8080/v1/",
  "authentication": "BearerApiKey",
  "credentialReference": "MY_API_KEY",
  "modelsPath": "models"
}
```

`baseUri` は HTTP(S) で API の接頭辞まで含め、末尾を `/` にします。ユーザー情報、query、fragment は不可です。`modelsPath` は省略なら models。相対パスだけを許し、上位への移動、バックスラッシュ、query、fragment を拒否します。未知の JSON 項目も拒否します。

`credentialReference` は秘密そのものではなく環境変数の名前です。上の例なら host プロセスの MY_API_KEY に実値を設定します。名前は英字又は `_` で始まり、以後は英数字又は `_` を使います。解決は各操作のメモリ内で行い Bearer ヘッダーに使います。既存 vault（秘密保管庫）への解決機能はありません。認証なしなら authentication=None と credentialReference=null を組み合わせます。実キーを endpoint、Actor 登録、prompt、モデル名、レポートへ書かないでください。

boss の probe は `GET {baseUri}{modelsPath}` を行います。HTTP 応答があることと、モデル取得に成功することは別です。成功応答の非空 `data[].id` が許可モデルの唯一の取得元になります。有効化には到達可能性、モデル取得成功、認証変数の存在（又は None）が必要です。変数が存在してもキーの推論権限までは分かりません。probe で推論は行わず、版は unknown です。

spawn は送信前に `kk-api-<生成ID>` の会話を保存し、`chat/completions` へ model とテキスト messages を送ります。InstructionReference は system、PromptReference は user の文字列としてそのまま使います。ローカルファイルを読んで展開しません。要求モデルの代替選択もしません。完全な stop の assistant テキスト応答だけを保存・返却し、tool/function 呼び出し、音声、複合入力、部分応答は受理しません。

履歴は `<project DB の親>/api-conversations/<session ID>.json` です。排他 `.lock`、一時ファイルと原子的な rename、保存時の版照合で部分書込みや古い版の上書きを防ぎます。利用中の lock を削除しません。プロセス再起動は最後に公開された履歴を読みますが、停電耐性の全保証ではありません。

resume は ID、Actor、endpoint 参照・設定、モデル、履歴を検査し、保存済み会話に新しい user テキストを続けます。履歴欠落は失敗し、endpoint 設定の変更で既存会話を別サービスへ転送できません。初回失敗では system/user のみ保持し、未完の user ターンを再開時に置き換えます。CLI の resume が渡す文脈ファイル参照も文字列なので、差し戻し本文が自動的に読まれると期待せず auditor と入力を確認します。

interrupt はローカルの処理中 HTTP をキャンセルします。提供側の停止や課金停止は保証しません。sandbox は未対応の助言扱いで、隔離は host の責任です。既定 timeout は100秒、既定再試行は0回です。組込み側のコンストラクターで分類済み network 障害にだけ1回の再試行を許せますが、CLI のオプションではありません。

根拠: [運用手順の API workers](../../docs/operations.md#openai-compatible-api-workers)、[OpenAiCompatibleWorkerAdapter](../../src/KittenKitten/AgentDispatch/Infrastructure/OpenAiCompatibleWorkerAdapter.cs)、[WorkerAdapterResolver](../../src/KittenKitten/AgentDispatch/Infrastructure/WorkerAdapterResolver.cs)、[Actor](../../src/KittenKitten/Registry/Domain/Actor.cs)。
