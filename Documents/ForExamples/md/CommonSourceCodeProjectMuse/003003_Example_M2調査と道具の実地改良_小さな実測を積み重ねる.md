# 003003 小さな実測を積み重ねる

同じ TEM-0013 の検証で、ワーカーは言語設定も読んだ。国や端末の設定を推測する代わりに、人間の boss 自身の作文から選別された材料を使う仕組みが、現場でどんな値を持ったかを見る。

```sh
kk --actor worker --json project language
```

```json
{"language":"ja","source":"detected","confidence":0.7036888532477947,"detected_at":"2026-11-20T14:25:45.058975+00:00"}
```

約0.704の confidence で ja。手動上書きではなかった。ただし、日本語の計画書が存在するからといって、その一枚だけが判定材料だったとは言わない。保存された値と、材料の出どころの説明を分ける。その慎重さは、先ほどのエラー DTO の実測にも通じていた。

次に Muse が受け取るのは、最終監査用の handoff だ。TEM-0013 の実記録では、パッケージを読み終えた確認前の状態は not_confirmed。対象チケットの新しい実質イベントも、プロジェクトの新しい手動イベントもなく、内容は古くなっていなかった。

この受け渡しを現行 CLI の入力で表す。HANDOFF は新規の出力先、AUDIT_SESSION は提出する監査者自身の実セッションである。

```sh
kk --actor operator handoff TEM-0013 --output "$HANDOFF"
kk --actor auditor handoff-confirm "$HANDOFF" --session "$AUDIT_SESSION" --summary "$READING_SUMMARY"
kk --actor auditor --json handoff-status "$HANDOFF" --session "$AUDIT_SESSION"
```

Muse は handoff.md だけでなく、manifest、全6文脈、指示、アーカイブ参照と参照先を読む。最新の状態を確かめ、確認と判定を記録して受理へ渡した。実記録では13件の claims が独立再計測で13件とも一致し、最終監査を通った。

ゲートが通ったことは、機械が文章の理解を採点したという意味ではない。誰がどの包みをどのセッションで読んだかが結び付き、その先の判断を追えるようになった。小さな実測が、次の担当に渡せる確かさになっていく。

[総目次](000000_Example_Index.md)
