# TOWER-9-FIXTURE 指示書（適合フィクスチャ 1.7.0 と仕様更新）

TOWER-9-REPUBLISH の実装の物差しを先に作るチケット。設計の正本は `docs/tower/TOWER-9-REPUBLISH_design.md`（第7章・第8章）。このチケットはフィクスチャと仕様文書と参照タワー（StubTower）を対象とし、製品実装（src/TowerPhp・src/Tower）は変更しない。

## 成果物

1. **適合フィクスチャ 1.7.0**（`tests/conformance/v1/`）:
   - `push.golden.json`: 設計第7.3.1 の `push_content_idempotency` グループ9件を新しいシーケンスで追加（既存ケース・既存シーケンスは1文字も変えない）。検査順の固定（内容単位の冪等は sha256 照合の後、スコープ検査の後）を含む。
   - `front.levels.golden.json`: 設計第7.3.2 の `deleted` グループ9件を、新しいドメイン `deleted` の setup 追加とともに加える（既存ドメイン・エントリ・ケースは変更しない）。可逆性ケースは「後続エントリで `deleted: false` を明示」の形で書く。
   - `entries.canonical.json`: 設計第7.3.3 の `entry.milestone.deleted` 1件を追加。
   - `manifest.json`: `conformance_version` を全ファイル 1.7.0 に上げ、digest と件数（push 32／front.levels 56／entries.canonical 33）を再計算する。
2. **参照タワー（StubTower）の追随**: `tests/conformance/ConformanceHarness` に内容単位の冪等（同一性キーの導出＋content hash 照合。検査順は 1→2→3→4→5→3'→6→7）と deleted マイルストーンの射影を実装し、新ケースが参照タワーで通る状態にする。参照タワーは「正しい実装」の参照であり、製品実装の写しにしてはならない。
3. **仕様文書の更新**（設計第8章のとおり）:
   - `docs/tower/TOWER_spec.md`: 2.1（deleted の位置づけ、sha256 = content hash の明記）、2.3（内容単位の冪等・同一性キー表・同一性の集約・削除の文言）、3.3（検査順に内容単位の冪等を 4・5 の後、6・7 の前の位置で差す。応答の `duplicate_of`）、9.1（deleted は配下チケットごと隠す・可視性とは別系統）。
   - `docs/tower/TOWER_domain_design.md`: 2.2（milestone payload の `deleted`）、4.2（検査順）。
   - `docs/tower/conformance.md`: 3.2（新演算子は不要の明記）、7.12 新設（decided item 4件: tower-push-content-idempotency-v1／tower-push-identity-key-v1／tower-front-milestone-deleted-v1／tower-milestone-deleted-mark-v1）、第8章に 1.7.0 の改訂履歴。
4. **検証**: ハーネスの `--self-test` が全件通り、新フィクスチャで参照タワーが全件通ること。既存ケースの意味が変わっていないこと（既存ファイルの差分は追加と版上げのみ）。
5. **ワーカー報告**: `docs/instructions/TOWER-9-FIXTURE_worker-report.md` に、変更ファイル・ケース件数・self-test と参照タワーの実行結果を書く。このファイルの作成が完了条件。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。
- リポジトリ外のパスへは一切ツールを使わないこと（参照資料は全てリポジトリ内にある）。
- 検証用コードはリポジトリ内の tests/ か tools/ に置くこと。リポジトリ外に調査用コードを作らないこと。
- commit / push / merge はしないこと。
- 設計に無い判断が要る場合は、推測で進めずワーカー報告に未決として書くこと。
