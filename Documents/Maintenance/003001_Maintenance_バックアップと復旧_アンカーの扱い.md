# 003001 アンカーの扱い

信頼アンカーは、ある時点まで確定した履歴の指紋を DB の外に残す仕組みです。原文や ZIP を復旧するバックアップとは別に保管します。workspace の `.mewmew-anchor/config.json` と `anchors.jsonl` をフォルダごと保存し、固定の `MewMew/anchor-projection.json` と Git 履歴も同じ案件の資料として扱います。

未導入の案件で、対象 DB・workspace を確定し、[付録の共通指定](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)を設定してから実行します。

```sh
kk --actor auditor --json anchor init
kk --actor auditor --json anchor checkpoint
kk --actor auditor --json doctor
```

登録済み Active な非 system Actor が必要です。`init` は config と世代ファイルを新規作成し、既存設定・世代を上書きしません。`checkpoint` は SQLite の整合一時コピーを使い、既存の全行、確定 prefix（履歴の先頭の確定区間）、旧 key を照合してから世代を追記します。その一時コピーは処理後に削除されるため、永続バックアップにはなりません。元 DB の移行・イベント追記・文脈生成は行いません。

checkpoint 成功時は返却の世代と `projection_path / projection_seq` を確認します。ローカル世代追記と config の到達最大世代更新の後、workspace 固定の `MewMew/anchor-projection.json` を一時ファイルと rename で置換します。`--mew-mew` を別配置にしても、この projection のパスは変わりません。projection 書込みだけ失敗した場合はコマンドも失敗しますが、追記済み世代は戻りません。失敗直後の config・世代・projection をそろえて調べます。

Git projection は最新 head の識別子と digest を外へ写したものです。CLI は Git commit や notes を実行しないので、通常の承認付き commit に含めます。**コミット済み projection が Git 履歴に残っている限り、ローカルアンカーの巻戻し・消失を検出できます。** doctor が読むのは現在の作業ツリーの固定パスです。履歴にだけ残る比較先は、通常の承認付き Git 操作で配置して照合します。

| 所見 | 意味と保守の対応 |
|---|---|
| anchor-unconfigured | 未導入。初回運用で採用方針を確認。過去に導入したはずなら消失を調査 |
| anchor-uncovered | 未発行または追加履歴が未確定。追加内容と取得済みバックアップを確認し、checkpoint を検討 |
| anchor-invalid | 設定・形式・部分末尾・対応構造等の異常。証拠を保存して停止し、行を切り詰めない |
| anchor-prefix-mismatch / anchor-rollback | 確定済み履歴の不一致、件数・key・世代の不足。上書きや再 init を止めて監査者へ |
| anchor-projection-mismatch | error。projection 先行、同世代 digest 等の不一致、有効なローカル chain の消失。seq／digest の両側を保全 |
| anchor-projection-invalid | warning。固定パスの JSON の形式・読取り異常。比較が成立しない理由を調べる |

古い projection が対応世代と一致すれば追加所見は出ません。projection 自体がなければ第1段の照合にとどまります。ローカルアンカーを失うと DB 外の照合基準を失い、Git に有効な比較先があれば消失の検出に役立ちますが、原バイトの復旧は別バックアップが必要です。

DB 単独や DB＋ZIP の改変はアンカーが無事なら検出できますが、DB とアンカーの両方を支配する相手、初回観測前・未確定区間の整合改変への保証はありません。Git を含む全体が支配される場合や独立保管を、この機能だけで解決するとは主張しません。不一致をファイル削除と init で消すと、比較すべき証拠を失います。

根拠: [Administrator の TRUST-ANCHOR](../Administrator/004001_Administrator_信頼と証跡_TRUST-ANCHOR.md)、[運用手順](../../docs/operations.md)、[MV4 の対象表・保証範囲](../../docs/MeOwVERsE_MV4_データ設計.md)、[TrustAnchorStore](../../src/KittenKitten/Core/Infrastructure/TrustAnchorStore.cs)。
