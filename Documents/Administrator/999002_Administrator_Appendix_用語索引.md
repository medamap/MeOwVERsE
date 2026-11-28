# 999002 用語索引

説明は本巻の運用上の意味です。英語の記録名は検索できるよう原綴りを残します。

| 用語 | 一行の説明 | 詳しく読む |
|---|---|---|
| accept（最終受理） | 監査 Accept を前提に、人間 boss または受理委任を使う担当が accepted にする操作。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| Actor | ID・種類・状態などを持つ、登録された操作主体。役割名だけでは権限を得ない。 | [001001](001001_Administrator_MeOwVERsEとは_役割の階層.md) |
| Administrator／auditor | 人間と chief Muse の監査の席。本巻では最終監査者を auditor とも呼ぶ。 | [001001](001001_Administrator_MeOwVERsEとは_役割の階層.md) |
| archive_warning | 本体操作が成功した後のアーカイブ保全失敗を示す出力。 | [004000](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) |
| audit_ready | 最新 handoff の Actor・session・鮮度等が最終判定へ進める条件を満たすこと。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| boss | Active な Human で IsBoss が真の人間。受理・委任等の権限の出所。 | [001001](001001_Administrator_MeOwVERsEとは_役割の階層.md) |
| calm／breeze／gout | 作業中の報告量を指定する3つの wind。未設定は calm。 | [005002](005002_Administrator_可視化_進捗windと言語の自動判定.md) |
| claims | 報告に含める機械照合用の主張。検証対象外の正しさまで保証しない。 | [003001](003001_Administrator_監査の作法_実測主義.md) |
| ContextFiles | 目的・現状・決定・未解決・次の行動・記憶をまとめる6文脈。 | [003001](003001_Administrator_監査の作法_実測主義.md) |
| Doctor | 記録と現物の不整合や未確認事項を読み取り、所見として返す診断。 | [004002](004002_Administrator_信頼と証跡_doctorの読み方.md) |
| force | 通常の状態機械外で状態を修復する、承認と理由が必要な操作。 | [003003](003003_Administrator_監査の作法_force操作と権限の境界.md) |
| handoff | 指示・文脈・アーカイブ参照等をそろえた引き継ぎパッケージ。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| HandoffConfirmed | パッケージと Actor と session を結ぶ読了確認の正本イベント。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| installation DB | 初期化と保存先の台帳を管理する導入側のデータベース。対象は root marker から解決。 | [002000](002000_Administrator_プロジェクトのライフサイクル_導入とウィザード.md) |
| intent | 外部操作の前に保存する実行意思。終端がなければ実結果の調査が必要。 | [003002](003002_Administrator_監査の作法_委任の設計と運用.md) |
| juncture（節目） | 開始・終了等のイベントから検出する、提示または記録の区切り。 | [002002](002002_Administrator_プロジェクトのライフサイクル_節目とクローズ.md) |
| KittenKitten | チケット・実行・検証・判定等を管理する本体。 | [001000](001000_Administrator_MeOwVERsEとは_全体像.md) |
| manifest | アーカイブや handoff の収録内容とハッシュを示す目録。 | [004000](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) |
| Memory／rollup | 引き継ぐ記憶と、原文を残しながら古い候補を機械抜粋する仕組み。 | [004000](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) |
| MewMew | KittenKitten の管理データ群の総称。文書配置先の名前にも使う。 | [004000](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) |
| Nyajesty | localhost 用のボード・相談・引き継ぎ・診断コンソール。 | [001000](001000_Administrator_MeOwVERsEとは_全体像.md) |
| Operator | 承認済み指示の実行、担当、証拠、一次確認を管理する役。 | [999001](999001_Administrator_Appendix_他の肩書きとの関連.md) |
| outbox | CLI のイベント増加を契機に snapshot を指定先へ出す設定。 | [005001](005001_Administrator_可視化_outboxと自動反映.md) |
| probe | Worker の認証・能力等を観測して登録簿へ保存する操作。 | [003003](003003_Administrator_監査の作法_force操作と権限の境界.md) |
| project.db | 個別プロジェクトのチケット等を保存する SQLite DB。 | [001000](001000_Administrator_MeOwVERsEとは_全体像.md) |
| projection | アンカーの最新 head を Git 履歴にも残せる JSON の写し。 | [004001](004001_Administrator_信頼と証跡_TRUST-ANCHOR.md) |
| quota | 外部実行の利用上限に分類される失敗。理由付き on_hold の対象。 | [999003](999003_Administrator_Appendix_こぼれ話.md) |
| review／Stage1 | 検証完了の報告を一次確認し、in_review へ進める区切り。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| snapshot | 閲覧用に read-only で出力するプロジェクト情報の JSON。 | [005000](005000_Administrator_可視化_snapshotと進捗ビューアー.md) |
| stale | handoff 生成後に関係する状態が進んで、再生成が必要な状態。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| TRUST-ANCHOR | 確定履歴の指紋を DB 外に残し、改変や巻戻しを照合する仕組み。 | [004001](004001_Administrator_信頼と証跡_TRUST-ANCHOR.md) |
| verdict | 根拠・Actor・モデル・session 等を付ける最終監査の判定。 | [003000](003000_Administrator_監査の作法_verdictとhandoffゲート.md) |
| watermark | snapshot では最大イベント連番。前回からの記録更新の目印。 | [005001](005001_Administrator_可視化_outboxと自動反映.md) |
| Worker | 指示を受けて作業し、成果と証拠と報告を戻す担当。 | [999001](999001_Administrator_Appendix_他の肩書きとの関連.md) |
| ZipDeKure | manifest とハッシュを付けてアクションの ZIP を作る部品。 | [004000](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) |
| マイルストーン | チケットを開発目的と期間の区切りで束ねる単位。 | [002001](002001_Administrator_プロジェクトのライフサイクル_マイルストーンと所感.md) |
| 進捗所感 | マイルストーンの最新状況を記入者・日時付きで残す文章。 | [002001](002001_Administrator_プロジェクトのライフサイクル_マイルストーンと所感.md) |
| 進捗率 | 受理件数の割合と Worker 自己申告 percent を区別して読む数値。 | [005000](005000_Administrator_可視化_snapshotと進捗ビューアー.md) |
| 委任 | boss が範囲・操作・期限を定めて発行し、範囲内で再利用する承認。 | [003002](003002_Administrator_監査の作法_委任の設計と運用.md) |
| 署名・ハッシュ連鎖 | 判定の帰属と記録のつながりを検査する材料。ログイン認証とは別。 | [001002](001002_Administrator_MeOwVERsEとは_設計思想.md) |
