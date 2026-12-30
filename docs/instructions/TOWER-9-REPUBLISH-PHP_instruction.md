# TOWER-9-REPUBLISH-PHP 指示書（PHP タワー: 内容単位の冪等）

設計の正本は `docs/tower/TOWER-9-REPUBLISH_design.md`（第2〜5章）。適合の物差しは TOWER-9-FIXTURE で入ったフィクスチャ 1.7.0。PHP タワー（`src/TowerPhp/`）に内容単位の冪等を実装する。C# タワーは対象外（別チケット）。

## 実装内容

1. **同一性キーの導出と検索**: `ILedgerRepository` に同一性キーでの検索（設計第12章の `findByIdentityKey()` 相当）を追加する。同一性キーは kind ごとに明示的に定義する: `milestone` = payload の `domain_id`＋`slug`、`ticket` = wire の `ticket_id`、`domain` = payload の `domain_id`。この3 kind 以外は冪等化の対象にしない（毎回新規として扱う）。
2. **検査 3' の追加**: `PushService::inspect()` に内容単位の冪等検査を差す。位置は意味上の順序で「1 認証 → 2 id 重複 → 3 sha256 照合 → 4 スコープ → 5 正本 → **3' 内容単位の冪等** → 6 名前衝突・凍結 → 7 状態遷移」。kind＋同一性キー＋content hash（既存の正規形 sha256）が全て一致する既存エントリがあれば、新しいエントリを作らず `duplicate` を返す。
3. **応答の拡張**: `PushResult` の duplicate 応答に `duplicate_of`（一致した既存エントリの id）を追加する。`watermark` は一致した既存エントリの watermark。head watermark は動かない。**id 単位の冪等（検査2）の duplicate には `duplicate_of` を付けない**（区別は有無で行う）。新しい status 値は作らない。
4. **索引**: 設計第12章のとおり `entries` に `(repository, kind, domain_id, ticket_id, sha256)` の索引を追加する（データ変換なし、索引追加のみ）。本番 DB への適用手順を `docs/tower/deploy-sakura.md` に追記する。
5. **適合**: フィクスチャ 1.7.0 の全ケース（push 32件を含む全ファイル）が PHP タワーで通ること。既存のスモーク（bootstrap／pages／login／levels／header／theme）と C# スイート全件が従来どおり通ること。
6. **ワーカー報告**: `docs/instructions/TOWER-9-REPUBLISH-PHP_worker-report.md` に変更ファイル・適合と各スモークの実行結果を書く。このファイルの作成が完了条件。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。
- リポジトリ外のパスへは一切ツールを使わないこと。
- 検証用コードはリポジトリ内の tests/ か tools/ に置くこと。
- commit / push / merge はしないこと。
- C# タワー（src/Tower/）と kk 本体（src/Cli・src/KittenKitten）は変更しないこと。
- 設計に無い判断が要る場合は、推測で進めずワーカー報告に未決として書くこと。
