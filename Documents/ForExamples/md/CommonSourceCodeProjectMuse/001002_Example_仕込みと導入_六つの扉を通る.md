# 001002 六つの扉を通る

導入の場面を、現在の MeOwVERsE の六段ウィザードでたどろう。人間が用意した目的と配置を plan JSON にまとめ、installation DB に登録する。既存の木を取り込む入口は次の形になる。

```sh
kk --registry-db "$REGISTRY" --actor boss --json project init --plan "$PLAN" --existing
```

最初の入力で全部が動くわけではない。提示が返り、Remote、Clone、Submodule、Datastore、MewMew、Branches と扉が続く。既存取り込みでは remote の検証を行い、既存の履歴と origin を守る。人間は一段ずつ提示を読み、その段の判断を返す。入力形式だけを示すと次のようになる。

```sh
kk --registry-db "$REGISTRY" --actor boss --json project approve "$PRESENTATION_ID" --result "$BOSS_RESULT" --decision approve
kk --registry-db "$REGISTRY" --actor boss --json project init --resume "$INITIALIZATION_ID"
```

ここで BOSS_RESULT は、その場で人間が書く確認結果である。本書は承認文や提示 ID を代筆しない。一段分の承認を、残る段の承認に読み替えることもない。

六段が完了すると step は complete、presentation は null になる。root に自動作成された `.meowverse/project.json` と登録簿の project_id を照合し、project DB と MewMew の置き場、登録する各役を確認する。`project switch` は legacy・情報用なので、ここでは案件外から `--project` で対象を明示する。最初の景色を保存する入力も置いておこう。

```sh
kk --registry-db "$REGISTRY" --actor boss project list
kk --registry-db "$REGISTRY" --project "$PROJECT_ID" snapshot --out "$FIRST_SNAPSHOT" --full
```

保存先の親ディレクトリは先に作り、datastore と MewMew の外を選ぶ。初回 snapshot の正確な返却値は引用できないので、件数や watermark をここで作らない。大切なのは、作業開始前の状態を、後の状態と見比べられる形で持つことだった。

[総目次](000000_Example_Index.md)
