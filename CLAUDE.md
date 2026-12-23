# CLAUDE.md

鈴 Suzu デスクトップマスコット：Mac 版（Swift / `Sources/`）と Windows 版（C# WinForms / `windows/`）の2本立て。
片方を直したら、もう片方にも同じ問題がないか確認すること。行動・物理のロジックは
`Sources/SuzuCore` と `windows/Suzu.Core` に同じ内容で2つあり、テストも対応している。

リポジトリ：https://github.com/Lis-louis/suzu-desktop-focus（公開）

## やりとりのきまり

- **返事・説明・コミットメッセージは日本語で書く**（コード中のコメントも日本語）。
- コミットとプッシュは **Lis-louis** で行う（2026-12-08 Louis【決定】。どのリポジトリでも同じ）。名前とメールは git の全体の設定に入れてある。リポごとに別の名前を入れない
- 利用者は Git や GitHub の用語（PR・マージ・ブランチなど）に詳しくないので、使うときは短く説明する。
- 手間の少ない進め方を好む：確認が済んだら main に直接入れてよい（PR を挟まなくてよい）。
  ただし `VERSION` を上げた push はその場で Release が公開されるので、上げる前に一言伝える。
- この Windows PC の `gh` はログインしていない。GitHub の状態は公開 API（curl）で見るが、
  認証なしは 1 時間 60 回までなので、Actions の見張りは間隔を空ける（1 分以上）。

## この Mac での作業

- Louis の Mac はこの 1 台だけ（2026-12-14）。push は HTTPS で Claude が行う：
  `GH=/Volumes/suzudeta/dev/project/lisorizon-MLX/build/tools/gh_2.106.0_macOS_arm64/bin/gh; git -c credential.helper= -c credential.helper="!$GH auth git-credential" push https://github.com/Lis-louis/suzu-desktop-focus.git main:main`
- この Mac で Windows 版を確かめるとき：`~/.dotnet` に .NET 8 SDK を入れてある。`dotnet test windows/Suzu.Core.Tests/Suzu.Core.Tests.csproj`、
  アプリは `dotnet build windows/Suzu/Suzu.csproj -c Release -r win-x64`（`-r win-x64` がないと osx 向けになって失敗する）。

## 配布

- 版は直下の `VERSION` だけ。上げて main に push すると Release が公開される。出す前・失敗したとき・自動更新を直すときは `release` スキルを使う

## 触る前に読むもの

`.claude/rules/` の文書は、その機能のファイルを開くと自動で読まれる。検索や sed で見ただけのとき、共用のファイル
（`MascotSimulation`・`Behavior`・`AppDelegate`・`AppController`）から触るときは自動で出ないことがあるので、**変える前に自分で読む**。

| 触るもの | 読む文書 |
|---|---|
| ボール遊び | `.claude/rules/ball.md` |
| 生活（食事・睡眠・家具・食べ物・保存・重なり順） | `.claude/rules/life.md` |
| 操作画面（コントロールパネル・設定・会話）・画面の書き出し | `.claude/rules/panels.md` |
| 床の高さ（Dock・タスクバー・全画面）・画像の向き | `.claude/rules/floor-and-sprites.md` |
| 配布・自動更新（`Updater`・`UpdateSplash`・インストーラー） | `release` スキル（`.claude/skills/release/SKILL.md`） |

- 新しい経緯や決まりは、この文書ではなく上の該当する文書に書く。ここには毎回必要なことだけを置く
