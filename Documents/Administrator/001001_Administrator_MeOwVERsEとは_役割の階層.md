# 001001 役割の階層

Administrator は、この巻では人間の boss とその chief Muse を含む監査の席を指します。ただし、二人の権限は同じではありません。Actor（登録された操作主体）の ID、種類、状態を記録したうえで、それぞれの責務を守ります。

| 席 | 判断と行動 | 境界 |
|---|---|---|
| boss | 目的、発行承認、委任、最終受理、例外承認 | Active な Human で IsBoss が真の登録。AI は名乗れない |
| auditor | 指示の設計、実測に基づく最終判定、引き継ぎ | 相談口は Active な非 system Actor の top-level タグを要求。Worker の起動は Operator へ |
| Operator | 承認済み指示の実行管理、担当・モデルの確認、一次確認 | 手動担当の登録だけでは CLI Worker の代わりにならない |
| Worker | 指示の範囲の作業、証拠と報告、必要な進捗報告 | 自分の報告だけで受理を確定しない |
| system Actor | 自動処理の実行者を記録 | 人間の承認者・作業担当・判定者にはしない |

`system:zipdekure` は migration（DB の構造・初期データの更新）が用意する自動アーカイブの主体です。通常の Actor 登録・変更の対象ではありません。

最終受理の権限の出所は boss です。通常は boss が `accept` を実行します。ただし実装には、boss が範囲と期限を定めた `acceptance` 委任を使って、Active な非 system Actor が受理する経路もあります。「AI の監査 accept が自動で人間の受理になる」という意味ではありません。委任でも最終監査 Accept が必要で、発行 boss の状態と委任の有効性を再確認します。詳しくは[委任](003002_Administrator_監査の作法_委任の設計と運用.md)を読んでください。

Actor ID は OS のログイン認証ではありません。`--actor boss` と書けば人間の意思を作れる、という仕組みでもありません。技術上の検査に加え、誰の判断に基づく操作かを運用で守ります。CLI の `actor register` には boss 化や top-level タグの指定はなく、初期の boss／相談担当の準備は導入経路・Registry サービスで行います。

根拠: [運用手順](../../docs/operations.md)、[Actor](../../src/KittenKitten/Registry/Domain/Actor.cs)、[RegistryService](../../src/KittenKitten/Registry/Application/RegistryService.cs)、[受理処理](../../src/Nyajesty/Common/Application/BossAcceptanceService.cs)。
