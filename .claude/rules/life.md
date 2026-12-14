---
paths:
  - "**/Life*.swift"
  - "**/Life*.cs"
  - "**/WorldObjects.*"
  - "**/ObjectWindow.*"
  - "tools/make_object_art.swift"
---

# 1 日の生活

## 1 日の生活（Mac・Windows とも 0.6.0 で導入）

- 現実の 60 分（設定で 30・60・120・カスタム）を鈴の 1 日として、起床・身支度・3 食とおやつ・お昼寝・夜の睡眠をくり返す。
  コアは Mac・Windows で同じ内容：`LifeClock`（生活時計・その日の予定）・`LifeState`（空腹・満腹・体力・眠気・機嫌・好奇心と変化量 `LifeRates`）・
  `LifePlanner`（生活の判断。台本ではなく時刻・状態・食べ物から毎回決める）・`WorldObjects`（机・椅子・食べ物の配置、座る位置、
  食べ物の予約と消費＝二重消費の防止）・`LifeSystem`（これらをまとめ、保存と復元）。Windows は `windows/Suzu.Core/` の同名の .cs。
- `MascotSimulation` の末尾「生活」の節：急ぎの用事（就寝・食事）は 1 秒ごとに見て、散歩などを切り上げて始める。
  食事は 近づく → 座る → ひと口／もぐもぐ を交互 → ごちそうさま。クリック・ドラッグ・食べ物を動かす／消すと中断（予約が外れ、食べ物は残る）。
  夜中にクリックで起こすと 25 秒起きていて、また眠る。行動が変わるときの後片付けは `leaveActivity`。
- コアの `Config.lifeEnabled` は既定オフ（既存のテストのため）。アプリの設定「生活リズムに従って過ごす」が既定オン。
  オンのときは元気度に生活状態の体力を、時刻に生活時計の時刻を使い、抽選では夜の睡眠を選ばない（予定で眠る）。
- 生活の行動は絵がなくても動く（`Pose.fallback` で近いポーズ → 立ち姿。吹き出しで補う）。家具・食べ物は manifest の `objects` に
  画像がなければ仮の絵（Mac `ObjectWindow.swift` の `PlaceholderArt`、Windows `ObjectWindow.cs`）。
  0.6.0 では家具・食べ物の 7 点（`obj_*.png`）を `tools/make_object_art.swift` でプログラムから描いて入れた（`swift tools/make_object_art.swift Resources/Sprites`）。
  鈴のポーズ（座る・食べる・眠るなど）の絵はまだない。素材の一覧は `docs/ASSETS.md`、
  ChatGPT 用のプロンプトは `docs/ASSET_PROMPTS.md`。
- 保存：Mac は UserDefaults の `lifeData`、Windows は `%APPDATA%\Suzu\life.json`（30 秒ごと・停止時・終了時）。
  予約は保存しない（再起動で食べ物が取られたままにならない）。「閉じている間も時間を進める」（既定オフ）なら、閉じていた間を最大 7 日分まとめて進め、食事はしたことにする。
- 重なり順は 椅子 → 鈴 → 机 → 食べ物。Windows は鈴のウィンドウが動くたびに最前面へ上がるので、重なっている机・食べ物を毎回上げ直す（`ObjectLayer.Restack`）。
- 動作確認：`SUZU_DEBUG_LIFE=1` で机・椅子・お寿司が出る。`SUZU_DEBUG_LIFE_TIME=11:58` で鈴の時刻をそこに合わせて起動する。
  テストは `Tests/SuzuCoreTests/LifeTests.swift` と `windows/Suzu.Core.Tests/LifeTests.cs`（同じ内容）。
