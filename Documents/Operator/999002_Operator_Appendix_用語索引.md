# 999002 用語索引

| 用語 | 一行の意味と読む先 |
|---|---|
| Operator | 指示を実行に運び、進捗・報告を監査へ戻す実行管理の席。[立ち位置](001000_Operator_オペレーターの役割_立ち位置.md)。 |
| boss／auditor／worker | 人間の最終判断者／最終監査者／作業担当。[他の肩書き](999001_Operator_Appendix_他の肩書きとの関連.md)。 |
| Actor | 操作や実行を帰属させる登録主体。[登録と probe](003000_Operator_ワーカー管理_actor登録とprobe.md)。 |
| Disabled／Active | 利用を無効／有効とする Actor の状態。[登録と probe](003000_Operator_ワーカー管理_actor登録とprobe.md)。 |
| probe | 認証状態やモデル等を取得する確認で、作業成功や残枠の保証ではないもの。[登録と probe](003000_Operator_ワーカー管理_actor登録とprobe.md)。 |
| model | worker に要求するモデルの正確な識別名。[spawn](002000_Operator_チケットの回し方_spawnとワーカー投入.md)。 |
| sandbox | 実行の制限設定で、実効性はアダプターによって異なるもの。[コマンド詳細](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)。 |
| project DB／workspace／MewMew | プロジェクト記録の保存先／作業場所／指示・報告の置き場。[コマンド詳細](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)。 |
| blocks／blocked-by | 着手を待つ依存を表す関係で、登録オプションと保存方向に注意するもの。[投入](002000_Operator_チケットの回し方_spawnとワーカー投入.md)。 |
| requires_info | prompt へ相手の最新報告を取り込む参照関係。[投入](002000_Operator_チケットの回し方_spawnとワーカー投入.md)。 |
| prompt | 指示・関連報告・文脈を組み立てた入力本文。[投入](002000_Operator_チケットの回し方_spawnとワーカー投入.md)。 |
| ContextFiles | 目的・状態・決定・未解決・次の行動・記憶の6文脈。[レポートと引き継ぎ](002003_Operator_チケットの回し方_レポートと引き継ぎ.md)。 |
| session 本体／試行 | 外部会話そのもの／spawn・resume ごとの実行記録。[セッション規律](001001_Operator_オペレーターの役割_セッション規律.md)。 |
| capture_provenance | ID の捕捉経路と呼び出し設定を保持する来歴。[セッション規律](001001_Operator_オペレーターの役割_セッション規律.md)。 |
| resume／bridge | 記録済み会話の継続／in_progress を interrupted に移す条件付きの橋渡し。[中断の扱い](002002_Operator_チケットの回し方_resumeと中断の扱い.md)。 |
| intent | 外部起動の前に保存する実行要求の記録。[中断の扱い](002002_Operator_チケットの回し方_resumeと中断の扱い.md)。 |
| quota | 有限な利用枠で、枯渇前に到達点を残す必要があるもの。[セッション規律](001001_Operator_オペレーターの役割_セッション規律.md)。 |
| calm／breeze／gout | 無風／温風／痛風という進捗の報告量の設定。[進捗報告](002001_Operator_チケットの回し方_進捗報告の作法.md)。 |
| snapshot／outbox | 画面用の読み取りデータ／CLI 成功時の自動出力先。[進捗報告](002001_Operator_チケットの回し方_進捗報告の作法.md)。 |
| watermark | イベントの最終連番など、更新の有無を判断する目印。[進捗報告](002001_Operator_チケットの回し方_進捗報告の作法.md)。 |
| claims／verified | 機械検証する主張／その一致結果で、検証完了と区別するもの。[レポート](002003_Operator_チケットの回し方_レポートと引き継ぎ.md)。 |
| Stage1／verdict／accept | 一次確認／最終監査意見／最終受理という別々の手続き。[立ち位置](001000_Operator_オペレーターの役割_立ち位置.md)。 |
| handoff／audit_ready | 引き継ぎパッケージ／本人の読了確認と鮮度等が整った監査可能状態。[レポートと引き継ぎ](002003_Operator_チケットの回し方_レポートと引き継ぎ.md)。 |
| DTO | code/kind/message/details のような定まった項目を持つ応答データ。[エラー](003002_Operator_ワーカー管理_エラー時の読み方.md)。 |
| endpoint／credentialReference | API 接続先／秘密を取り出す環境変数名の参照。[API worker](003001_Operator_ワーカー管理_APIワーカー.md)。 |
| archive_warning | 確定済み操作に付随する保全失敗の警告。[レポート](002003_Operator_チケットの回し方_レポートと引き継ぎ.md)。 |

根拠は各リンク先に示しています。
