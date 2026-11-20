# 003002 エラー時の読み方

失敗を読むときは、まず要求が届いたのか、操作は確定したのか、実行がまだ生きているのかを分けて調べます。画面の失敗だけで spawn や report を繰り返すと、重複実行や重複報告を作るおそれがあります。

`--json` の失敗は DTO（決まった項目を持つ応答データ）で返ります。次は `--db` の値不足です。

```json
{"code":"cli_failed","kind":"unknown","message":"--db requires a value.","details":null}
```

`code` は失敗の識別子、`kind` は分類、`message` は読める説明、`details` は既存の診断証拠です。証拠のない場合は null。以前の外側の `error` 項目を読むスクリプトは `.message` 等へ直します。分岐には `code` と `kind` を使い、メッセージ全文の一致へ依存しません。

必須値不足、未知のオプション、整数等の型変換失敗は `cli_failed / unknown` で対象の引数名と条件を示し、終了コード1です。引数を結び付ける段階で失敗すれば、DB 作成、マイグレーション（保存形式の更新）、委任照合を行いません。まず named option を見て、綴り・値・型を直します。たとえば `--percent` に小数を入れず、[付録](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)の整数範囲を確認します。

| kind | Operator が確認すること |
|---|---|
| auth | 認証・登録状態と権限。boss を名乗って回避せず設定担当へ渡します。 |
| quota | 利用枠と保存済み到達点。再試行前に保留と費用の判断を相談します。 |
| context | 会話や文脈の限界。既存 ID・保存文脈と引き継ぎを確認します。 |
| model_unavailable | 要求モデルと probe／実行時カタログ。勝手に別モデルへ替えません。 |
| network | 到達性と実行の確定状況。安全に再試行できるか確認します。 |
| sandbox | 隔離と作業範囲。制限解除で続行せず必要条件を相談します。 |
| unknown | code、対象状態、証拠を調べ、根拠が不足すれば停止します。 |

サービスの入力検証等は、ArgumentException なら cli_failed、InvalidOperationException なら invalid_status、権限拒否なら auth_required 等に対応します。予期しない障害は `cli_failed / unknown` と `An unexpected error occurred.` を返し、内部情報や stack trace は公開しません。引数不足と同じ分類でも、message がこの固定文なら内部原因を推測して修復せず、要求・時刻・対象・終了コードを添えて Maintenance へ渡します。

通常モードは stderr、JSON モードは stdout に DTO を返します。probe の成功応答内の `error` はネストした診断 DTO で、終了コード0でも認証失敗を示し得ます。一方、report/review の `archive_warning` や outbox の stderr 警告は、確定済み操作に付随する保存・出力の失敗です。元の処理をやり直す前に `show` と返り値を照合します。

問い合わせには、秘密を除いた実行引数、対象 DB／workspace、チケット、intent／session、code／kind、保存された証拠、最後に確定した操作をそろえます。「たぶん成功」で空欄を埋めず、不明と記します。

根拠: [ErrorMapper](../../src/KittenKitten/Common/Domain/AdapterError.cs)、[CLI 定義](../../src/Cli/Program.cs)、[運用手順のエラー形式](../../docs/operations.md#cli-json-エラー形式error-dtov11-への移行)、[MV5](../../docs/MeOwVERsE_MV5_プロトコル設計.md)。
