# TOWER-M2-6 (C#): TOWER-M2-1〜5 の C# タワーへの写し — 指示書

設計正本: `docs/tower/TOWER-M2_design.md`（MCT-0033 で受理済みの設計）

## 前提と進め方

- TOWER-M2-1〜5（PHP）の写し。設計 9.3 の規則: C# の遅れが1ステージを超えないよう、M2-1〜5 のどれかが進むごとに追従し、次のステージを始める前に追従させる。駆動の区切りは監査者がその都度指示する。
- PHP 側の実装が正本の振る舞い。仕様書（設計）が唯一の正本で、PHP と食い違う場合は監査者に報告して止まること（勝手にどちらへも寄せない）。

## 範囲

- `src/Tower/`（C# タワー）へ M2-1〜5 の全機能を写す: ブートストラップと初期登録、利用者登録 API とロール、ユーザーページと管理ページ、プロフィールとアイコン、チケットの徽章。
- ファイル名・クラス名・メソッド名は PHP 側と揃える（設計 9.5）。

## 受け入れ（設計 9.2 M2-6 のスケッチ）

1. C# の適合スイートが PHP と同じフィクスチャ（版を上げたもの）で通る。
2. TOWER-M2-1 の受け入れ 1〜6 が C# で同じ結果を出す。

## 作業の規則（全 M2 チケット共通）

- 作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと。
- dotnet の実行は `zsh -lc` で包み、`NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US` を付けること。
- 検証用の使い捨てコードはリポジトリ内の `tools/` かテストに置くこと。
- 作業が終わるまでターンを終えないこと。完了時は `docs/instructions/TOWER-M2-6_worker-report.md` に報告（写した範囲、適合の実測結果、PHP との差異があればその内容）を書くこと。報告が無い状態は未完了とみなす。
