# TOWER-11-FIXTURE 指示書

## 前提

- 設計の正本は `docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md`（MCT-0050、受理済み）。本書と設計が食い違う箇所は本書（boss の裁定）が勝つ。
- boss の裁定（2026-12-16、未決 D-1〜D-15）: 全て設計の推奨どおり。ただし **D-4 は堂島の修正込みで確定**——段階1（段階なしアカウント）の天井は `summary_open` ではなく **`full_closed`（バイタル）**。つまり段階なしアカウントの見え方は匿名と同じ。設計書 §3.3 の対応表と第8章の「認証済み・段階なし」の行は、この裁定で読み替えること。

## やること

設計書第9章のとおりに、適合フィクスチャを **1.7.1 → 1.8.0** へ上げる。

1. `tests/conformance/v1/front.levels.golden.json`: `vitals` 群（匿名と段階1のバイタル）と `stages` 群（段階2・段階3）を設計書 9.4 の範囲で追加する。既存ケースのうち匿名の期待値が変わるものは設計書 9.3 の列挙に沿って直す。認証済み（boss／top-auditor）のケースは一切変えない。
2. `tests/conformance/v1/front.golden.json`: 匿名ケースの期待値を新しい匿名キャップ（バイタル）に合わせて確認し、要るものだけ直す。
3. decided items は設計書 9.2 の4件を追加する。
4. `docs/tower/conformance.md` に 7.14 節と改訂履歴を足し、`docs/tower/TOWER_spec.md` と `docs/tower/TOWER-M2_design.md` の該当箇所を設計書第10章のとおりに更新する（SPEC 分は本チケットに含める）。
5. 参照タワー（StubTower）に段階の最小実装を入れ、新フィクスチャで適合が通る状態にする。ハーネスに「利用者を作って段階を付け替えてサインインする」手段が要る場合は、それも本チケットで足す。
6. manifest の digest を再計算し、全ファイルの版表記を 1.8.0 に揃える。

## 完了条件

- ハーネスの self-test が全件通過し、参照タワーが新フィクスチャ 1.8.0 に全件適合する。
- ワーカー報告 `docs/instructions/TOWER-11-FIXTURE_worker-report.md` に、変更したケースの一覧（追加・期待値変更・無変更の別）と self-test／適合の実測結果を書くこと。この報告ファイルが出来るまでターンを終えないこと。

## 作業規則（共通）

- 作業ディレクトリはこのリポジトリのルート。bash は必ず `cd <このリポジトリの絶対パス> && ` で始めること。リポジトリ外のファイルへのツール使用は禁止。検証用の使い捨てコードは repo 内の tools/ かテストに置くこと。
- 製品コード（`src/`）は変更しない。対象は `tests/conformance/`、`src/` のうち参照タワーとハーネス（tests/conformance 配下のもの）、`docs/tower/` の仕様文書のみ。
- commit / push / merge はしない。
