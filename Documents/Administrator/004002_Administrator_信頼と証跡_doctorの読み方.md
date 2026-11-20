# 004002 doctorの読み方

Doctor は、記録と現物の食い違いや未確認事項を読み取る診断です。`kk --actor auditor --json doctor` で確認します。診断の終了0は処理成功であり、健全性の合格証ではありません。severity（深刻度）、code（所見の種類）、subject（対象）、evidence（根拠）を一つずつ読みます。

CLI の doctor は read-only です。DB の移行、文脈再生成、ファイル修復、孤児削除、委任の再評価、未終端 intent の補完を行いません。所見を読む前に状態が書き換わらないことが、監査の助けになります。

| 所見 | 何を調べるか |
|---|---|
| manual-unacknowledged | 手動変更の内容・理由・承認を読み、Nyajesty で確認済みにする |
| ticket-stalled | 更新から滞留している仕事の実態を調べる。CLI 診断の基準は1日 |
| juncture-unpresented | 提示対象の通過済み節目を人間に提示したか調べる |
| vcs-intent-pending／rollback-intent-pending | 実行意思の先行記録に終端がない。Git と外部サービスの実結果を調べ、二重実行を避ける |
| archive-legacy | 古い ZIP の保全状態を調べる |
| archive-snapshot-invalid | DB 内の保全データの整合を調べる |
| archive-missing-recoverable | DB から復元できる欠落 ZIP。復元前に保存先を確認する |
| document-uncaptured | 参照文書の原バイトが未採取。復元できるとは扱わない |
| document-version-invalid／document-diverged／artifact-missing | 保存版の不整合、現物との差、参照先の欠落を区別する |
| anchor-unconfigured | アンカーが未導入 |
| anchor-uncovered | 未発行または追加分が未確定 |
| anchor-invalid | 形式異常・部分行など。自動切詰めしない |
| anchor-prefix-mismatch／anchor-rollback | 確定履歴の不一致／確定件数・key・世代の不足 |
| anchor-projection-mismatch | error。projection が先行、同世代が不一致、有効なローカル chain を失った等 |
| anchor-projection-invalid | warning。固定パスの JSON が不完全・未対応・読取り不能等 |

このほか、文脈の鮮度、DB・参照ファイル、孤児、CLI probe、system Actor の初期登録、未確定の実行、文脈 GC の trash 等も対象です。構成された Host の message-watch が返す `gateway-buffer-drops`／`boundary-trace-drops` は、バッファからの破棄や追跡記録の脱落を示します。生存期間中の累積カウンターであり、現在ファイルが消えたかどうかとは別です。

所見の消し方から考えず、原因と影響範囲を確かめます。文脈が古いなら `context` で再生成して再診断します。保全済み ZIP や採取文書の欠落なら明示復元を検討します。未確定実行なら Operator／Maintenance と実プロセスを確認します。再診断の結果と対応理由も監査の証拠に残します。

根拠: [運用手順](../../docs/operations.md)、[DoctorService](../../src/KittenKitten/Doctor/Application/DoctorService.cs)。
