# 004000 MewMewと自動アーカイブ

MewMew は指示、報告、判定、検証結果、記憶と成果物の保全を支える管理データです。参照があることと、原バイトを採取済みで復元できることは別です。管理対象のすべてが自動で ZIP に入るわけではありません。

CLI の `report`、`review`、`verdict`、`accept` は、状態と記録のコミット成功後に ZipDeKure を呼びます。report はコピーした本文と report・claims・検証結果の JSON、review は最新 report 本文と Stage1 判定 JSON、verdict／accept は最新 report 本文があればそれと各判定 JSON を収集します。JSON は `MewMew/Actions/<ticket>/<token>.json` に置きます。

action token は `report_`、`review_`、`verdict_`、`accept_` に元レコード UUID の N 形式（ハイフンなし）を続けたものです。成功出力には `action_token`、`archive`、`archive_warning` が付きます。保全成功なら warning は null です。保全だけ失敗しても本体の操作は成功済みで、終了0、archive は null、warning に理由・token・files が返ります。

警告があれば、原因を直して返却された token と files で `archive <ticket> --action <token> --files <paths...>` を実行します。同じ UUID token の既存アーカイブは再利用され、重複を作りません。元の report や verdict をもう一度提出する必要はありません。既存 ZIP が欠落・破損した場合は `archive restore` の復元経路を調べます。レコード JSON 自体の保存に失敗した場合の再配置手順は[運用手順](../../docs/operations.md#アーカイブと文書の保全・復元)にあります。

指示書、差分、claims が参照した先の証拠、任意の成果物はこの自動収集に含まれません。必要なものは明示的な archive で保全します。ZIP の収集→manifest 作成と SHA-256（内容の指紋）の計算→DB との照合→ZIP 配置という手順で保全し、取り残された staging は Doctor の調査対象になります。

記憶を小さくする memory rollup は、古い／多すぎる Memory を機械的に抜粋してまとめる別機能です。自動実行も CLI コマンドもありません。MCP の `rollup_memory` で実行し、既定は30日・100件です。`max_age_days` と `keep_count` は非負整数で、古さまたは件数超過に当たる候補をまとめます。ticket 省略はプロジェクト共通、指定時はそのチケットだけで、混ぜません。

critical（最重要）項目と既存 summary は折り畳みません。原文は削除・書換えせず、原文から summary へのリンクを保存し、通常一覧と `50_memory.md` は新しい summary を表示します。先頭は機械的抜粋である旨を示し、各抜粋は最大200 Unicode scalar＋省略記号です。LLM の解釈による要約ではありません。MCP の `get_memory` で元 ID の全文に戻れます。

根拠: [運用手順](../../docs/operations.md)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[機能定義](../../docs/MeOwVERsE_MV7_KittenKitten機能定義.md)。
