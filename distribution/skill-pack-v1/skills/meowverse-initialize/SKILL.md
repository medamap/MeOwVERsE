---
name: meowverse-initialize
description: MeOwVERsE の新規プロジェクト初期化を、トップレベル口での文脈取得と申し送りから始め、boss 承認付きウィザードへ引き渡す。
---

配布元は `$MEOWVERSE_SOURCE/distribution/skill-pack-v1/`。初回は同フォルダの README.md の導入・JSON アダプター・CLI の呼び方を読む。本体ソースや docs の知識を前提にしない。

[references/start.md](references/start.md) に従う。最初に auditor の `pull_context`、次に `append_note` を用い、初期化の計画と未確定事項を保存する。初期化前はチケットが存在しないので `propose_instruction` のための架空のチケットを作らない。

トップレベル口は worker を操作しない。初期化 CLI は口の外にある boss 操作で、監査者の名乗りを boss へ変更して承認しない。第1段の presentation を取得したら「開始できた」と記録する。全6段完了とは区別する。
