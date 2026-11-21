# 003001 必須項目が教えてくれた不具合

調査を支える道具自身にも、現場で使って初めて見える穴があった。受理の委任を扱う入力で、必須の理由を付け忘れる。問題の形は次の一行だ。

```sh
kk --actor auditor --json delegation grant --operations acceptance --milestone M2
```

理由がない。それなのに返ってきたのは「An unexpected error occurred.」だった。何を直せばよいかが見えない。オペレーターは都合のよい理由を足して先へ進むだけで済ませず、現場の不具合として道具側へ返した。

ARG-VALIDATION-DTO の調査では、CLI フレームワークの引数バインド例外が、予期しない例外として処理されていた。共通の入口で引数の不備として扱い直す修正が入り、プロジェクトは次の取り込み境界で修正版を採用した。

TEM-0013 では、同じ理由欠落の入力を一度だけ試して、次の stdout を保存している。

```json
{"code":"cli_failed","kind":"unknown","message":"Required argument '--reason' was not specified.","details":null}
```

終了コードは1、stderr は空。新しい委任は作られていない。code と kind が別の分類に変わったわけでもない。直ったのは、利用者へ返す説明と、バインド失敗時に処理を進めない境界だった。

今度は、人間もオペレーターも、次に直すべき項目を読める。ワーカーの失敗を取り繕わず、入力、出力、終了値を持ち帰ったことが、道具の改善へつながった。

[総目次](000000_Example_Index.md)
