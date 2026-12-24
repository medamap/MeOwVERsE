# ISSUE-BRIDGE-1: 外部参照（external_refs）の基盤 — スキーマ v29

設計正本: `docs/ISSUE-BRIDGE_design.md` §3-1、§5。先に全文を読むこと。

## 背景

kk チケットと GitLab／GitHub Issue の橋（ISSUE-BRIDGE）の土台。未起票キュー EXTREF-1（2026-12-06 の CSCP 要望：チケットへ外部 Issue 参照を複数貼り、番号から検索できる）を本チケットへ吸収する。GROUP-1 は対象外。

## 実装するもの

1. 追加型移行でスキーマ v28 → v29。新テーブル `external_refs`（設計 §3-1 の列構成）。既存テーブル・列・データは変更しない。
2. TrustAnchorStore の版別テーブル証明へ v29 を追加する（v28 までの検証は不変に保つ）。
3. CLI 動詞（いずれも `--actor` 必須、出力は既存動詞と同じ JSON 形式）:
   - `kk ref add <ticket> --service github|gitlab --repo <owner/name> --number <n> --url <url> --role bridge_issue|reference`
   - `kk ref list <ticket>`
   - `kk ref find --service <s> --repo <r> --number <n>`（該当チケットを返す）
4. `kk show <ticket>` の出力に `external_refs` 配列を含める。
5. 検証: 同一 (service, repository, number, role) の二重登録は冪等（既存を返す）。URL と番号の不整合は検査しない。

## 事実（実測済み。推測で足さない）

- 現行スキーマは v28（2026-12-20 本番化）。移行の前例は corrections（MCT-0057）。
- 新しい kk は旧版 DB を開いた時点で自動移行する。**テストで他プロジェクト（CSCP／Legacy89DiskKit／OHM）の実 DB を開かないこと**。検証は一時 DB で行う。
- スキーマを上げる実装が develop に入る時点で CSCP へ連絡する家の規則がある。マージ前に監査者へその旨を明示すること（連絡自体は監査者が行う）。

## 受け入れ条件

- 移行テスト: v28 の一時 DB を開くと v29 へ移行し、既存チケットが無事に読める。
- ref add → list → find → show の往復が一時 DB で通る。
- 全スイート全緑（件数の内訳を報告に書く）。self-test 515/515（不変）。
- 変更は対象ファイルのみ。`git add -A` 禁止。

## 範囲外

- Issue の発行（BRIDGE-2）・状態取得（BRIDGE-3）。gh／glab は本チケットでは呼ばない。
