# 004001 TRUST-ANCHOR

信頼アンカーは、ある時点まで確定した履歴の指紋を DB の外に残す仕組みです。DB 内だけでハッシュを作り直せる状況に、別の照合先を足します。バックアップとは役割が違います。

```sh
kk --actor auditor anchor init
kk --actor auditor --json anchor checkpoint
kk --actor auditor --json doctor
```

init は workspace の `.mewmew-anchor/config.json` と `anchors.jsonl` を新規作成します。既存設定・世代を上書きしません。checkpoint は SQLite の整合した一時コピーから計算し、既存の全行と確定 prefix（確定済みの先頭部分）・旧 key の一致を確認してから追記します。元 DB の移行、イベント追加、文脈生成はしません。Active な登録済み非 system Actor が使え、boss の承認を消費しません。

第1段の保証範囲は、データ設計の次の文言どおりです。

> DB 単独の改変・末尾削除・DB+ZIP の協調改変は、アンカーファイルが無事なら検出できる。DB とアンカーの両方を支配する攻撃者への耐性は主張しない。初回観測前・未確定区間の整合改変も保証しない。hash は復旧資料ではなく、この機能は DB や ZIP を復旧しない。

第2段は、ローカル世代の追記と high-water（到達した最大世代）の更新後、固定の `MewMew/anchor-projection.json` を一時ファイル＋rename で置き換えます。`--mew-mew` の別配置とは独立して workspace 配下のこのパスを使います。最新 head の project_id、epoch、format、seq、anchor_digest 等を含み、checkpoint 出力の `projection_path` と `projection_seq` で書込みを確認できます。projection 保存に失敗するとコマンドは失敗しますが、追記済みローカル世代は戻しません。

運用手順の保証文言は次のとおりです。

> コミット済み projection が Git 履歴に残っている限り、ローカルアンカーの巻戻し・消失を検出できる。

CLI はこのための Git commit や notes を自動実行しません。利用者が通常の承認付き commit に含めます。Doctor が読むのは現在の作業ツリーの projection なので、履歴だけに残る場合は、承認された Git 操作で比較先へ配置する必要があります。未 commit のファイルだけでは独立した保全になりません。DB／anchor と Git 履歴の双方を支配する攻撃者への保護、独立ストレージ、自動復旧は提供しません。

`anchor-prefix-mismatch` や `anchor-rollback` を見たら、元の資料を保全して調べます。ファイルを消して init し直すと、調べるべき差を新しい基準で隠してしまいます。復旧には別に整合 DB バックアップが必要です。保証対象の表と固定列の完全な定義は[データ設計の TRUST-ANCHOR](../../docs/MeOwVERsE_MV4_データ設計.md#trust-anchor-第1段2026-11-15)を参照してください。

根拠: [データ設計](../../docs/MeOwVERsE_MV4_データ設計.md)、[保証と Git projection の運用](../../docs/operations.md#ローカル信頼アンカーと-git-projection第12段)、[TrustAnchorStore](../../src/KittenKitten/Core/Infrastructure/TrustAnchorStore.cs)。
