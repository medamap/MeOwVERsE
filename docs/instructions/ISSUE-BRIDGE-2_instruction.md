# ISSUE-BRIDGE-2: kk issue publish — チケットから Issue を発行する

設計正本: `docs/ISSUE-BRIDGE_design.md` §3-2、§4。前提: ISSUE-BRIDGE-1（external_refs）が受理済みであること。

## 実装するもの

新動詞 `kk issue publish <ticket> --host github|gitlab --repo <owner/name> [--assign <user>]`。

1. チケットの指示書（instruction_ref の実ファイル）全文を本文として Issue を発行する。本文の末尾に機械可読マーカー `<!-- kk: ticket=<ticket-id> project=<project-id> -->` を付ける。タイトルはチケットのタイトル。
2. 発行には `gh issue create`／`glab issue create` を使う（Program.cs の `--github-cli`／`--gitlab-cli` で差し替え可能に。既存 CliVcsAdapter の方式に倣う）。kk はトークンを保持しない。
3. 発行が成功したら external_refs へ role=bridge_issue で登録する（番号・URL は CLI の出力から取る）。
4. 冪等: そのチケットに bridge_issue の参照が既にあれば、新規発行せず既存の参照を返して正常終了する（`already_published: true` を出力に含める）。
5. 失敗時: CLI が失敗したら Issue を作らず、外部参照も登録せず、理由を添えて非ゼロで終わる。中途半端な記録を残さない。

## 実験台での確認（実装中に実測して報告へ書く）

- GitHub 側で Devin が反応する付け方（assignee 指定かメンションか）は、OHM-Kitten の使い捨て Issue で1回だけ実地確認し、結果を報告に記録する。確認できなければ未決として報告に残す（推測で既定にしない）。
- **課金ガード（必須）**: Devin を実際に反応させる最初のアクションの前に、Devin 側の画面でキャンペーンのクレジット（$200、2027-01-23 期限）が正しく適用されていて、クレジットを超えた分や有料シート等で請求が発生しない状態であることを確認する。請求が発生しうる状態なら、そこで止めて未決として報告に残す（boss の判断なしに課金側へ進まない）。

## 受け入れ条件

- 一時 DB ＋ 使い捨てリポジトリ（または CLI スタブ）で、発行 → external_refs 登録 → `kk show` で参照が見える、の往復が通る。
- 二重発行が起きないこと（冪等テスト）。
- CLI 失敗時に記録が残らないこと（失敗テスト）。
- 全スイート全緑。self-test 515/515（不変）。対象ファイルのみの変更。

## 範囲外

- Issue／PR の状態取得（BRIDGE-3）。チケット状態の自動変更は一切しない。
