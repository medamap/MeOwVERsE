# 003003 force操作と権限の境界

force は通常の状態機械では許されない状態修復のための経路です。テスト失敗や利用上限を見えなくするための「成功ボタン」にはしません。理由、承認者、実行者、承認 ID、変更前後が後から見える形で残ります。

```sh
kk --actor boss --json force-grant --reason '実結果を確認した上で状態記録を修復する承認'
kk --actor operator force KKT-0123 --to ready --reason '対象記録と実ファイルを照合した具体的理由' --auth AUTHORIZATION-ID
```

`force-grant` は boss が発行する一回限りの承認です。返った ID を使います。有効な委任に force が含まれる場合は、その ID で範囲内の force を行えます。通常の受理は監査 Accept を確認する `accept` によって行います。force で見た目を accepted にした記録を、通常の受理証拠と混同しません。

boss 専用の主な操作は、初期化の開始・段の承認・放棄、委任の発行・取消、force 承認の発行、取消を含む通常の手動状態変更、Actor 登録・probe、ブランチ戦略・節目雛形の設定、outbox の変更です。受理は人間 boss または明示委任の経路です。マイルストーンの作成・close・所感、進捗報告、言語・wind の変更には、実装上 boss 専用でないものもあります。役割名だけから権限を推測せず各経路を確認します。

手動 transition には狭い例外があります。in_progress のチケットに外部セッション本体の記録が一つ以上ある場合、登録済み非 system Actor は理由付きで interrupted にできます。セッションの状態は問いません。これはプロセス停止ではありません。実行中の Worker を止める必要があれば `interrupt` を使います。その他の手動 transition の boss 制限、cancel の boss 制限、accept の経路は別に残ります。

Actor の状態は Active（使用可能）、Disabled（無効）、Excluded（除外）です。CLI/API Worker は probe による認証成功等の条件を満たして有効にします。CLI の probe は boss 専用で、結果の取得ができれば、認証失敗結果でも終了0になるため `is_authenticated` と `error` を読みます。system Actor を担当や承認者に転用しません。状態・タグ等の管理には Registry サービスの経路があり、架空の `actor enable` コマンドはありません。

手動操作の未確認表示は、handoff の読了確認とは独立です。Nyajesty の Doctor で内容を読んで acknowledge（確認済みと記録）すると確認者・UTC・`ManualOperationAcknowledged` が残ります。CLI に acknowledge コマンドはありません。

根拠: [CLI](../../src/Cli/Program.cs)、[運用手順](../../docs/operations.md)、[RegistryService](../../src/KittenKitten/Registry/Application/RegistryService.cs)。
