# ハウトゥユーズ

**実装状況: 実装済み**

最初の1チケットを、登録から受理まで実際に通す手順です。コマンドの細部はルート README の「最小の使い方」と「コマンド一覧」が正本で、ここでは流れと勘所を示します。役割の意味は [役割（ロール）](roles.md) を先に読んでください。

## 0. 前提

- [クイックインストール](quick-install.md) で `kk` が使えること。
- プロジェクトが初期化済みであること（初期化はスキルパックの手順に従い、boss の承認を経て完了します）。
- 関係する Actor（boss／auditor／operator／worker）がプロジェクトに登録され、worker の probe が通っていること。

## 1. 指示書を用意する（監査者・boss）

チケットの出来は指示書で決まります。最低限、次を書きます。

- 目的（何を・なぜ変えるか）
- 変更してよい範囲と、触ってはいけない範囲
- 完了の条件（何が揃えば終わりか。テストの合格とレポートの提出を含める）
- 検証の方法（どのコマンドで確かめるか）

指示書は MewMew の `Instructions/` に置きます。ここで情報を出し惜しみすると、ワーカーは推測で埋めてきます。**人間側から必要な情報を全て提示する**ことが、このシステムの大前提です。

## 2. チケットを登録して ready にする（オペレーター）

```sh
kk --actor operator --json register --title '変更の目的' --instruction Instructions/task.md --assignee worker
kk --actor operator ready KKT-0001
```

## 3. ワーカーを実行する（オペレーター）

```sh
kk --actor worker spawn KKT-0001 --model <probe済みモデル> --prompt '承認された指示全文'
```

spawn の前に intent が記録され、二重起動は防がれます。実行中は、ログと成果物の更新を見守ります。一定時間まったく動きが無ければ、まず理由を聞き（聴取）、指示を直して同じセッションで続行させるのが原則です（`kk resume`）。

## 4. レポートと一次確認（ワーカー→オペレーター）

ワーカーは成果物と claims（成果物とハッシュの一覧）を添えて報告します。

```sh
kk --actor worker report KKT-0001 --file <レポート> --claims <claims.json>
kk --actor operator review KKT-0001 --model <モデル> --session <セッション> --reason '検証の根拠'
```

空の claims は「証拠照合済み」という意味ではありません。実物と突き合わせてから review に進みます。

## 5. 最終監査と受理（監査者→boss）

監査者は差分と証拠を検証し、スキルパックの `submit_verdict` で判定を出します。合格でも、チケットはまだ in_review です。最後に boss が内容を確認して受理します。

```sh
kk --actor boss accept KKT-0001 --reason '監査結果と成果物を確認した受理理由'
kk --actor operator --json show KKT-0001
kk --actor operator --json doctor
```

## 詰まったとき

- 実行が不確定（プロセス消失・固着）になったら、DB を直接触らず、reconcile → resolve の正規手順で閉じます（[運用手順](../operations.md)）。
- 権限で止まった、認証が切れた、といった停止は、専用のエラーコードで記録されます。コードの意味は operations.md と `kk doctor` の出力を参照してください。
- 判断に迷う事態（仕様の解釈、範囲の拡大）は、ワーカーやオペレーターが独断せず、監査者と boss に上げます。
