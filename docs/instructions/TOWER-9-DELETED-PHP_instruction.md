# TOWER-9-DELETED-PHP 指示書（PHP タワー: deleted マイルストーンの射影）

設計の正本は `docs/tower/TOWER-9-REPUBLISH_design.md`（第9章）。適合の物差しは TOWER-9-FIXTURE で入ったフィクスチャ 1.7.0（front.levels の `deleted` グループ）。PHP タワー（`src/TowerPhp/`）のフロント射影に deleted マイルストーンの扱いを実装する。

## 実装内容

1. **deleted の解決**: マイルストーンの現在の deleted 状態は同一性集約（MCT-0035）と同じ規則で読む——その `deleted` を持つ最新のエントリの値。持つエントリが無ければ false。型が boolean でない `deleted` は不正として扱う（push 側の却下は本チケットの範囲外。読み取りでは boolean のみを有効とする）。`LedgerIdentity` に boolean の解決（`boolOf('deleted')` 相当）を追加する。
2. **射影からの除外**（`ProjectionService`）:
   - deleted なマイルストーンのカードは出さない。マイルストーンのページは 404。
   - そのマイルストーンに現在束縛されているチケットは、一覧・集計（totals と by_milestone）・未割当の節に出さず、チケットページは 404。
   - ドメイン自体のページは残る。認証済みの全量ビューでも隠れる（deleted は可視性ルールとは別系統）。
   - `deleted: false` が明示された後続エントリが来れば全部戻る（可逆）。省略では戻らない。
3. **適合とスモーク**: フィクスチャ 1.7.0 の全ケースが PHP タワーで通ること。既存スモーク（pages／login／levels／header／theme／bootstrap）が従来どおり通ること。deleted の実測用スモークを `tools/` に1本追加し（deleted なマイルストーン＋配下チケット＋戻しの3局面）、結果を報告に書く。
4. **ワーカー報告**: `docs/instructions/TOWER-9-DELETED-PHP_worker-report.md` に変更ファイル・適合と各スモークの実行結果を書く。このファイルの作成が完了条件。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。
- リポジトリ外のパスへは一切ツールを使わないこと。
- 検証用コードはリポジトリ内の tests/ か tools/ に置くこと。
- commit / push / merge はしないこと。
- C# タワー（src/Tower/）と kk 本体は変更しないこと。
- 設計に無い判断が要る場合は、推測で進めずワーカー報告に未決として書くこと。
