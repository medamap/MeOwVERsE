# 001000 全体像

MeOwVERsE（ミャーバース）は、AI に頼んだ開発を「指示した」「動かした」「証拠を確認した」「受け入れた」と順番に記録する道具です。会話の勢いで完了扱いにせず、次の担当者が記録から状況を取り戻せるようにします。

Nyajesty（ニャジェスティ）は人間と監査者のコンソールです。localhost 用の Web 画面に、ボード、相談、引き継ぎ、診断を用意します。KittenKitten はチケット、実行セッション、報告、判定を管理する本体です。MewMew は管理するデータ群の総称で、配置上は指示書や報告書を置くディレクトリにもこの名前を使います。ZipDeKure は、そのうち成果物を manifest（収録ファイルとハッシュの目録）付き ZIP にまとめる部品です。

仕事は boss（人間の責任者）→ Administrator／auditor（最終監査者）→ Operator（実行管理者）→ Worker（作業担当）の順に渡します。人間が目的と受入条件を決め、監査者が実行できる指示にし、Operator が登録済み Worker を起動します。報告が戻ったら一次確認、最終監査、人間の受理を経ます。監査者がよいと判断しただけでは受理されません。

典型的な初期化後の配置は次の形です。保存ディレクトリ名は plan で指定するため、必ず実際の plan と照合してください。

```text
project/
  .git/                         開発履歴
  MeOwVERsE/                    道具本体の submodule
  datastore/project.db          チケットなどの SQLite データベース
  MewMew/project-plan.md         目的と計画
  MewMew/Instructions/           指示書
  MewMew/Reports/                提出された報告
  MewMew/Actions/                自動アーカイブ用の確定レコード
  ContextFiles/                 次の担当者が読む6つの文脈
  .context-generations/         文脈の世代
  .mewmew-anchor/                導入した場合の信頼アンカー
```

SQLite は記録を保存するデータベースです。installation DB はプロジェクトの初期化と保存先の台帳を管理し、project.db は個別の仕事を管理します。対象は project root の `.meowverse/project.json` から解決し、`project switch` の履歴は使いません。名前の似た二つの DB を取り違えないことが、監査の最初の確認です。登録簿なしの互換経路に残る `.mewmew` 探索と、plan の `datastore` 配置も同じとは限りません。

根拠: [概要](../../docs/MeOwVERsE_MV1_概要.md)、[データ設計](../../docs/MeOwVERsE_MV4_データ設計.md)、[運用手順](../../docs/operations.md)。
