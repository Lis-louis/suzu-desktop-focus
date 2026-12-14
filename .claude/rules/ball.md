---
paths:
  - "**/Ball*.swift"
  - "**/Ball*.cs"
---

# ボール遊び

## ボール遊び（Windows 版 0.5.0・Mac 版 0.5.3 で導入）

- 物理は `windows/Suzu.Core/Ball.cs`（床で弾む・転がる・画面の端で跳ね返る・つかんで投げる）。
  行動は `Activity.PlayBall`（`Behavior.cs` の `BehaviorSpec`・`MascotSimulation.StepPlayBall`）：ボールへ小走りで寄り、届いたら蹴る。
  時間が来たらボールが止まるのを見届けて終わり、終わったら 150 秒は自分からは遊ばない。
- ボールがないのに遊び始めると `MascotSimulation.WantsBall` が立ち、App 層（`AppController.UpdateBall`）が鈴の手元にボールを出す。
  鈴が自分で出したボールは、遊び終わって 6 秒たち止まっていれば片付ける。メニュー・コントロールパネルから出したボールは残す。
- 表示は `windows/Suzu/App/BallWindow.cs`（模様が転がりに合わせて回る。ドラッグで投げる・クリックで弾む）。
- 設定「ボール遊びをする」（`AllowBallPlay`・既定オン）。テストは `CoreTests.cs` の `BallTests`。
- 動作確認：環境変数 `SUZU_DEBUG_BALL=1` を付けて起動すると、1.5 秒後にボールが出る。
- Mac 版：物理は `Sources/SuzuCore/Ball.swift`、行動は `MascotSimulation.swift` の `stepPlayBall`（Windows と同じ内容。
  Mac はポイント単位なので速さの倍率 `SpeedScale` はない）。表示は `Sources/SuzuApp/BallWindow.swift`、
  出し入れは `AppDelegate` の「ボール」の節。テストは `SuzuCoreTests.swift` の `BallTests`。
  `SUZU_DEBUG_BALL=1 .build/debug/Suzu` で同じように確かめられる。
