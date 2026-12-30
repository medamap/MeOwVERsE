# TOWER-M2-8: 起票者バッジの出所（creator の publish 拡張）— 指示書

設計正本: `docs/tower/TOWER-M2_design.md` 第6章（MCT-0033 で受理済みの設計）

## 背景（2026-12-20、MCT-0043 の本番確認で実測した事実）

- 本番タワーの台帳では、ticket エントリ 909 件全ての `actor_id` が NULL である。現在の publish 経路（kk tower hold / push）はエントリの actor を積荷に載せない。
- そのため TOWER-M2-5 の起票者バッジは本番の全チケットで「未設定」のままである。設計の前提「起票者は ticket エントリで足りる」は、publish されたエントリについては成り立っていない。
- 他の4役（operator / report / verdicts）は TEM-0547 の payload 拡張で点灯済み（MCT-0043 で本番実測済み）。

## 範囲

1. **publish 側（CSCP 管轄、冬木と合意のうえで実施）**: ticket の publish 積荷に `creator`（起票者の完全な同一性、例 `"creator": "actor:delegate-1:writer"`）を載せる。値は CSCP ローカル台帳のチケット登録 actor から取る。形は TEM-0547 の `operator` 拡張と同じ流儀。
2. **タワー側（PHP、本チケットの主作業）**: `TicketBadgeService` の起票者の読みを「最新の ticket エントリの actorId、無ければ payload の `creator`」とする（エントリ側が優先）。`creator` の無い publish では従来どおり未設定（後方互換）。
3. 適合フィクスチャ: decided item を追加し版を上げる（ケース追加は任意）。

## 受け入れ

1. `creator` を含む publish のチケットで、認証済み射影の起票者バッジがその同一性を示す。
2. エントリ actorId が在るチケットでは、payload の `creator` よりエントリ側が優先される。
3. `creator` の無い publish でも受理され、起票者は未設定で出る（後方互換）。
4. 新規スモークが全項目合格し、既存スモーク（フロント一式と test_tower_* ）と適合（現行数）が全件合格。

## 作業の規則（全 M2 チケット共通）

- タワー側の作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと。
- 検証用の使い捨てコードはリポジトリ内の `tools/` かテストに置くこと。
- publish 側の変更は CSCP の通常の流れ（冬木）で行い、合流の段は堂島と冬木で声をかけ合う。
- 作業が終わるまでターンを終えないこと。完了時は対応するワーカー報告ファイルに報告を書くこと。
