# 004000 doctorの読み方と対処

Doctor は記録と現物を読み比べる健診です。[付録の共通指定](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)で対象を固定してから、定期点検、版更新・復元の前後、保全警告の発生時に実行します。

```sh
kk --actor auditor --json doctor
```

終了0は診断の処理成功です。各項目の `severity`（warning / error）、`code`（種類）、`subject`（対象）、`evidence`（根拠）を読み、前回からの変化を残します。CLI doctor は読取り専用で、DB 移行、修復、文脈生成、孤児削除、委任再評価、intent 補完は行いません。実行自体が失敗した場合は所見0件と扱わず、パス・Active Actor・読取権限・DB の互換性とエラー本文を調べます。

次の「停止」は関連する再実行・上書きを止めて資料を保全する運用上の目安です。severity の代替ではなく、経過観察にも担当者と次回確認を決めます。

| 実在する code | 意味・安全な初動 |
|---|---|
| context-missing / context-stale / context-inconsistent / context-status / context-manual | 文脈の欠落・古さ・不一致。DB とパスを確かめ、`kk --actor auditor context` で再生成し再診断。生成失敗なら権限・リンク・ロックを確認 |
| context-generation-remnant | 非現行世代の残存。読取り中の可能性があるので経過観察し、[明示 GC](004001_Maintenance_日常保守_データの整理.md)で整理 |
| context-gc-trash-leftover | 中断 GC の残り。次の明示 GC で回収。未知の項目なら削除前に停止 |
| orphan-document / orphan-zip | DB 参照外の現物。将来の指示書や手動保存物の可能性を確認し、所有者に照会。自動削除しない |
| artifact-missing / archive-missing | DB 参照先の欠落。保存先取り違えとバックアップを確認。復元可能性を次の code で見分ける |
| archive-missing-recoverable | DB の保全内容を検証できた欠落 ZIP。記録済み出力先を確認して明示 restore |
| archive-legacy | DB 単独復元ができる保全版がない。原 ZIP があれば preserve、欠落ならバックアップを調査 |
| archive-snapshot-invalid / archive-hash / archive-manifest / archive-invalid | 保全データ・ZIP・manifest の不整合。上書きを止め、DB と現物を保全して監査者へ |
| document-uncaptured | 原バイトが未採取。現物と承認された ref を確認して capture。過去版が戻せるとは扱わない |
| document-version-invalid / document-diverged | 保存版の異常／現物と最新版の差。差は通常編集の場合もある。新規採取や上書きの前に意図と時刻を確認 |
| anchor-unconfigured / anchor-uncovered | 導入方針または確定していない追加分を確認。既設アンカーの消失を未導入で片付けない |
| anchor-invalid / anchor-prefix-mismatch / anchor-rollback / anchor-projection-mismatch | 確定履歴・世代の異常。停止・保全・監査者へ。再 init で差を隠さない |
| anchor-projection-invalid | warning でも照合資料が読めない状態。壊れた JSON・形式・権限を確認 |
| cli-version-warning | CLI probe の版が不明、無効、または30日超。boss と worker を確認して再 probe。終了0だけでなく認証結果を見る |
| system-actor-missing / system-actor-invalid | ZipDeKure 用 system Actor の不在・不正。書込先・版・移行状態を調べ、system 権限を利用者に付けて代替しない |
| ticket-stalled / manual-unacknowledged / juncture-unpresented | 仕事の滞留、手動操作の未確認、人間への未提示。Operator／Administrator へ対象と根拠を渡す |
| vcs-intent-pending / rollback-intent-pending | 外部作用の終端記録なし。Git と外部サービスの実結果を調べるまで再実行を止める |
| execution-intent-pending / execution-intent-stale | 未終端の実行意思。5分超の reserved / launching に stale 警告。時刻だけで死亡・所有権解放と判断しない |
| execution-recovery-required / execution-unowned-attempt / execution-intent-inconsistent | 未確定実行や所有・試行の不整合。新規起動を止め、Operator と実プロセス・証拠を確認 |
| execution-result-unknown | 実行不在は確認したが結果不明。終了時刻の推定や成功判定を足さず、残る制約を渡す |
| verdict-chain / session-parent-mismatch / session-attempt-number / session-active-duplicate | 判定連鎖・本体と試行の整合異常。台帳や ID を手編集せず、調査資料を保全 |

Host の message-watch が構成されている場合の `gateway-buffer-drops / boundary-trace-drops` は、その生存期間内のバッファ破棄・追跡脱落の累積です。通常 CLI doctor に必ず出る項目とは扱いません。ファイルの現時点の欠落と区別し、監視の容量・保持条件と影響を確認します。

対処後は同じ指定で再診断し、元所見、行った操作、理由、結果、残った制約を記録します。ロックファイルの削除、events・署名・状態の SQL 編集、実行したと推定した成功の追記を保守の近道にしません。実行復旧の権限と証拠は [Operator のエラー対応](../Operator/003002_Operator_ワーカー管理_エラー時の読み方.md)、判断は [Administrator の Doctor](../Administrator/004002_Administrator_信頼と証跡_doctorの読み方.md)と合わせます。

根拠: [DoctorService](../../src/KittenKitten/Doctor/Application/DoctorService.cs)、[SqliteDoctorSource](../../src/KittenKitten/Doctor/Infrastructure/SqliteDoctorSource.cs)、[ZIP・文脈の検査](../../src/KittenKitten/Doctor/Infrastructure/SqliteDoctorInspection.cs)、[実行の診断](../../src/KittenKitten/Doctor/Infrastructure/SqliteExecutionDiagnostics.cs)、[運用手順](../../docs/operations.md)。
