# TOWER-0 指示書: 適合フィクスチャとテストハーネス

対象マイルストン: TOWER-M1（オンラインMeOwVERsE）
実装リポジトリ: MeOwVERsE repo（Mac: /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE）

## 目的
C# / PHP 二重実装の物差しを先に固定する。仕様（基本仕様 v1.0＋ドメイン設計 companion）から、言語非依存の適合フィクスチャと、両実装が同じフィクスチャで検証できるテストハーネスを作る。

## 入力（仕様の正本）
- 基本仕様: MeOwVERsE-mgmt の MewMew/Staging/MCT-0015/TOWER_spec.md（VM 写し: ~/workspace/TOWER_spec_draft.md）
- ドメイン設計: MewMew/Staging/MCT-0016/TOWER_domain_design.md（VM 写し: ~/workspace/TOWER_domain_design_draft.md）
- 本チケットの作業開始時に、両文書を repo の docs/tower/ へ取り込む（台帳アーカイブと repo の両方を正本とする）。

## 成果物
1. フィクスチャ置き場 `tests/conformance/`（版つき。形式は JSON）:
   - エントリ正規形のサンプル（全 kind の最小例と代表例、sha256 つき）
   - Push／Pull／Queue／Dequeue の要求・応答ゴールデン（正常系・冪等再送・expected-version 不一致・リース期限切れ）
   - 規則ケース集: スコープフィルタ、名前衝突（name_conflict）、正本検査（not_authoritative）、可視性評価順
2. ハーネス: フィクスチャを読み、対象実装の HTTP API を叩いて応答を照合する実行器（実装言語は C# とし、PHP 実装の検証にも同じハーネスを使う）。
3. フィクスチャの版管理規則（変更＝仕様変更として扱う手続き）を docs/tower/conformance.md に書く。

## 作法
- 初版フィクスチャは仕様からの手書きで作る（ドメイン設計 第10章 項目8 の推奨 (c) ハイブリッド）。C# 実装ができた段階で生成物との突合せを行う運用を conformance.md に明記する。
- ワーカーはコミット・push・マージをしない（監査者が行う）。
