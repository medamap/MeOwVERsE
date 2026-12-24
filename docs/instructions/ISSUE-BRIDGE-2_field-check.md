# ISSUE-BRIDGE-2 実地確認メモ（監査者・堂島が実測、2026-12-24）

前提: boss が Devin の「使用状況と制限」画面を確認済み（2026-12-24 17:28）。プラン Free、オンデマンド残高 $10.00、ChatGPT クラウドクレジット $200.00（期限 2027-01-23）、メッセージごとの上限 $5。課金ガードの前提条件は満たされていた。

## 実測したこと

1. 使い捨て Issue を作成: https://github.com/medamap/ohm-kitten/issues/1 （タイトル "[field-check] Devin bridge check (MCT-0076, disposable)"、本文に小さな作業依頼つき）。
2. 付け方の確認:
   - リポジトリの割り当て可能ユーザー（gh api repos/medamap/ohm-kitten/assignees）は `medamap` のみ。**Devin は assignee として現れない**（＝割り当てでは付けられない）。
   - Issue へ `@devin-ai` メンションのコメントを投稿（17:29 JST）。約5分後も Devin 側の反応なし（ボットのコメントなし、PR なし）。
3. 結論（実測）: **Devin の GitHub 連携が medamap/ohm-kitten に対して有効になっていない**。付け方の問題ではなく、リポジトリ側の連携有効化が先に必要。
4. クレジット消費: セッションは1つも始まっていないため **$0**。請求の兆候もなし。

## 第2ラウンド（2026-12-24 17:39〜17:43、boss が GitHub 側で Devin.ai Integration を更新した後）

- boss が GitHub 側で Devin.ai Integration を更新済み（画面に「Devin.ai Integration was updated for the @medamap account.」）。ただしスクショでは Repository access の一覧が切れていて ohm-kitten が対象に入ったかは未確認。また画面には「Devin.ai Integration is requesting an update to its permissions.」という権限更新リクエストも表示されていた（未承認の可能性）。
- 再確認の実測: assignees は依然 medamap のみ。`@devin-ai` メンションを新規投稿（17:39）しても約4分で反応なし（ボットのコメント・PR・担当変更いずれもなし）。消費は引き続き $0。
- 容疑者（切り分け済みでない）: (a) Repository access の対象に ohm-kitten が実際には入っていない、(b) 権限更新リクエストが未承認で連携が完全に働いていない、(c) Devin 側（app.devin.ai）の連携設定でリポジトリ有効化が別途必要。
- 次の手: boss が GitHub の Settings → Applications → Devin.ai Integration で Repository access に ohm-kitten が含まれることと、権限更新リクエストの承認状態を確認する。あわせて app.devin.ai 側の連携設定で ohm-kitten が接続済みリポジトリに出るかを確認する。その後に Issue #1 で再々確認する。

## 第3ラウンドと公式ドキュメントの裏取り（2026-12-24 17:52〜18:0x）

- GitHub 側設定は boss のスクショで確認済み: Repository access は All repositories、Permissions 一式付与済み、権限更新バナーは消滅。容疑者1・2は消えた。
- 第3ラウンド: `@devin-ai` メンション（17:52）→ 約4分無反応。追加で `/devin` から始まるコメント（17:57）→ 約1分無反応（コメントは medamap のものだけ）。
- **Devin 公式ドキュメント（docs.devin.ai/integrations/gh）の記載が決定的だった**: 組み込みの起動は「**オープンな PR へのコメントの先頭に `/devin`**」のみで、「**Issue へのコメントは無視される**」と明記されている。GitHub App は Issue の assignee になれないため、GitHub では「Issue を Devin に割り当てる」も存在しない（Linear／Jira にはある）。
- **正しい手順**: GitHub Issue から Devin を始めるには、app.devin.ai で **Automation** をリポジトリごとに作る（トリガー = Issue／Issue コメントのイベント、条件 = ラベルまたは `/devin` で始まるコメント、プロンプト = Issue 本文に従う等）。Automation があれば、kk 側から gh で `/devin` コメントを投稿して起動できる。
- 橋の設計への含意: 設計の前提「発行 → 割り当て／メンションで Devin が反応する」は、正確には「発行 →（リポジトリに Automation が設定済みなら）`/devin` コメントで起動」になる。前提条件が1つ増えるだけで、橋の形は変わらない。MCT-0076 の報告と設計メモへの反映は監査の段で行う。
- 次の手: boss が app.devin.ai で ohm-kitten 用の Automation を作成 → 堂島が Issue #1 で再確認し、セッションが始まったら消費を実測する。消費はここまで $0。

## 第4ラウンド： Automation 経由で起動成功（2026-12-24 18:22〜18:24）

- boss の依頼で姉さんが app.devin.ai に Automation「/devin Issue Fix」を作成（有効、トリガー = Issue comment Created、対象 medamap/ohm-kitten、条件 = 本文が `/devin` で始まること、実行者 Junichi Joubi）。URL: app.devin.ai/automations/52bc1f7730d9468f98279d19f719e14e。
- 堂島が 18:22:39 JST に新しい `/devin` コメントを投稿 → **18:23:59 JST（約80秒後）に Devin（app/devin-ai-integration）が PR #2 を開いた**。PR は指示どおり `devin-field-check.md` を新規作成し、README の要約2行を書いたもの（+2行）。**橋の往路（Issue 発行 → `/devin` コメント → Devin が作業 → PR）が実証された**。
- **消費の実測（2026-12-24 21:15、姉さんが boss の指示で使用状況画面を実読）**: ChatGPT クラウドクレジット $200.00 → **$199.95**、オンデマンド残高 $10.00 のまま不変、プランは Free のまま。**今回のセッション（Issue を読んで2行のファイルを作り PR を開くまで）の消費は $0.05**。使い捨ての軽い作業の値であり、本番チケットでは当然もっと掛かる前提で読むこと。クレジットを外れた請求は発生していない。これで実地確認の未実測は無くなった。

## 後始末（2026-12-24 21:38 決着）

- PR #2 は boss の指示を受けて姉さんがマージせずクローズした（closed／not merged を読み戻しで確認済み）。Issue #1 は実地確認の記録として開いたままにする。橋の本番利用では使わない。
- **boss 決定： OHM-Kitten の駆動を Devin 経由の経路で再開する**（pause-20261216-005 へ resumption_20261224 として記録済み）。対象は指示書を固定できる自己完結した実装チケットのみで、手順2待ちの残件は対象外。最初の実チケットは藤堂が候補と Issue 文面を用意し、姉さん経由で boss へ報告してから開始する。最終受理は藤堂。MCT-0077（kk issue sync）の駆動可否は引き続き boss の判断待ち。
