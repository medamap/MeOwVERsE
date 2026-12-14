# TOWER-2-CS 作業報告 (MCT-0021) — 監査者補完

本報告は、ワーカーセッションが往復試験の直前でターンを終えたため、残工程（適合・全スイート・往復試験）を監査者（堂島）が実施し、報告を補完したものである。実装本体はワーカーセッションの成果であり、測定値はすべて監査者の再実行による。

## 1. 結論

| 項目 | 結果 |
|---|---|
| 第1部: C# タワー Push 写し（`src/Tower/`） | 完了。適合 **69/69**（監査者が新規 DB で再実行） |
| 第2部: kk クライアント動詞（`src/KittenKitten/Tower/` 新規プロジェクト＋ `src/Cli` 配線） | 完了。**両タワーで往復を監査者が実測**（§3） |
| kk スキーマ | **v27 のまま無変更**（`SqliteTicketingDatabase.cs` は diff なし）。クライアント状態は MewMew 配下の別ファイル `tower-client.db` に分離 |
| 全スイート | Domain 721/721、Contract 502/502、E2E 411/411（計 1,634、回帰なし） |
| self-test | 207/207（フィクスチャ無変更） |

## 2. 第2部の設計（実装の形）

- 動詞: `kk tower hold <kind> --payload <json> [--ticket <id>]`（エントリを作り未送信として保持。sha256 は正規形からクライアント側で計算）、`kk tower push`（保持分を送信。受理／duplicate のときだけ送信済みにし、却下は理由つきで保持に残る）、`kk tower pull`（保存 watermark 以降を取り込み、レプリカへ適用できたときだけ watermark を進める）、`kk tower state`（watermark／保持／却下／レプリカの表示）。
- 接続: `--tower-url`（環境変数 `MEOWVERSE_TOWER_URL`）、`--tower-repository`（同 `MEOWVERSE_TOWER_REPOSITORY`、既定 cscp）。トークンは環境変数 `MEOWVERSE_TOWER_TOKEN` からのみ読み、ディスクやログに書かない。
- クライアント状態: `<MewMew>/tower-client.db`（リポジトリごとの watermark、保持エントリ、却下記録、レプリカ `tower_replica_entries`）。kk 本体のスキーマには一切触れていない。

## 3. 往復試験（監査者実施、2026-12-15）

ノード1 = MeOwVERsE-mgmt プロジェクト（actor mint）、ノード2 = その複製。タワーは新規 DB＋シードで起動。

**PHP タワー（リポジトリ pull）**:
1. ノード1が domain（木の根）を hold → push: **accepted、watermark 1**
2. ノード1が milestone を hold → push: **accepted、watermark 2**
3. ノード2が pull: domain と milestone を適用、**watermark 2**、レプリカに両エントリ
4. オフライン試験: ノード1が milestone を hold した状態でタワーを停止 → push は失敗するが**エントリは保持に残る**（保持 1 件を確認）→ タワー再起動 → 再送 push: **accepted、watermark 3**、保持 0 → ノード2が pull して watermark 3 に追随

**C# タワー（リポジトリ queue）**: 同じ流れで domain＋milestone の push が **accepted（watermark 1, 2）**、ノード2の pull で両エントリ適用（watermark 2）。

試験で作ったクライアント状態（mgmt の tower-client.db とノード複製）は監査後に除去済み。

## 4. 監査所見（いずれも受理を妨げない軽微なもの）

1. `tower hold` のヘルプ文はペイロードを位置引数（`<payload-json>`）と書くが、実際の束縛は `--payload` オプション（位置引数は kind のみ）。ヘルプ文の訂正が望ましい（後続の小チケット候補）。
2. 到達不能なタワーへの `tower push` が汎用の「An unexpected error occurred.」を表示する。状態の正しさ（保持が残る）は保たれているが、接続エラーをそのまま示す方が親切（同上）。

## 5. 経緯の透明性メモ

- ワーカーセッション（ses_d89ff0b3…、tools=105）: 第1部の写し、第2部の実装（新規プロジェクト、サイドカーストア、CLI 配線、ヘルプ）まで到達し、往復試験の開始直後で end_turn。報告ファイルは無かった。
- 残工程（ビルド確認、全スイート、適合 69/69、両タワー往復、スキーマ無変更の確認、本報告）は監査者が実施・作成した。実装コードへの監査者の変更はない。
