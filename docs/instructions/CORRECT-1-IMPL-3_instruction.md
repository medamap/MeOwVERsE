# CORRECT-1-IMPL-3: 入口合成の規則の実装 — 指示書

設計の正本は repo の `docs/CORRECT-1_design.md`（MCT-0056）。本チケットは設計の決定 D-3 の実装である。前提: CORRECT-1-IMPL-1（corrections ストア）。実装担当は堂島圭介。

## 範囲

1. Spawn の合成順を設計書5.1の契約どおりに固定する: (1) 元の指示、(2) オペレータの明示プロンプト（あれば「# Operator instruction」節）、(3) pending な是正の全件を登録順に（各是正は「# Correction <連番> (id: …, origin: …)」の見出しつき）、(4) 失敗経験の節、(5) 進捗 wind の節、(6) 言語の節、(7) staging の節。
2. 現行の「明示プロンプトがあれば保存済み是正は superseded として消費する」規則を廃止する。明示プロンプトがあっても是正は配送され、起動受理時に delivered になる。
3. 消費の確定は現行どおり（起動が受理された時点）。配送対象はその起動に含めた是正の全件。
4. supersede の経路を設計書5.4の3つに揃える: (1) プロンプト付き verdict reject で pending 全件を supersede（IMPL-1 で移行済みのものの拡張）、(2) `kk correct --supersedes`（IMPL-2）、(3) チケットが accepted／cancelled に達したら pending を superseded として閉じる。
5. Resume の文脈 JSON: `verdict_instruction` を `corrections` 配列（pending 全件、登録順、id／source／author／prompt）へ置き換える。互換のため、この版では `verdict_instruction`（最初の verdict 由来の是正があれば）も併記する。

## 受け入れ条件（機械判定）

1. pending な是正が2件あるチケットの spawn で、入口に両方が登録順に現れる（合成結果のテストで判定）。
2. 明示プロンプト付きの spawn でも是正が配送され delivered になる（superseded にならない）。
3. チケットの accept で pending が superseded として閉じる。
4. Resume の文脈 JSON に corrections 配列が入り、verdict_instruction の併記がある。
5. C# スイート3種が全件合格。
6. 着地時に CSCP へ入口の振る舞い変更を連絡した記録がワーカー報告に残っている。

## 作業規則

- 1チケット1コミット。対象ファイルは明示して add する。
- commit の前に CSCP へ「ちょっとまって」を送る。
- ワーカー報告を `docs/instructions/CORRECT-1-IMPL-3_worker-report.md` に書くこと。
