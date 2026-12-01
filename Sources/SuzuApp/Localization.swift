import Foundation
import SuzuCore

/// アプリの表示言語。設定画面から切り替えられる（既定は日本語）。
enum AppLanguage: String, CaseIterable, Identifiable {
    case ja, en

    var id: String { rawValue }

    /// 選択肢としての表示名（どちらの言語でも読めるよう自言語で表記）
    var displayName: String {
        switch self {
        case .ja: "日本語"
        case .en: "English"
        }
    }

    /// 日本語と英語の文言から、現在の言語のものを選ぶ
    func pick(_ ja: String, _ en: String) -> String {
        self == .ja ? ja : en
    }

    /// 鈴の頭上に出す記号の表示文字列
    func emoteText(_ e: Emote) -> String? {
        switch e {
        case .none: nil
        case .stretch: pick("ん〜", "Mmm~")
        case .munch: pick("もぐもぐ", "Nom nom")
        case .yummy: pick("おいしい♪", "Yummy♪")
        case .hungry: pick("ぐぅ…", "Grumble…")
        case .yawn: pick("ふぁ…", "Yawn…")
        default: e.rawValue
        }
    }

    /// コントロールパネルに出す「いまの様子」
    func activityText(_ a: Activity) -> String {
        switch a {
        case .idle: pick("のんびり立っている", "Standing around")
        case .walk: pick("お散歩中", "Taking a walk")
        case .lookAround: pick("きょろきょろしている", "Looking around")
        case .turnAway: pick("あっちを見ている", "Looking the other way")
        case .doze: pick("うとうとしている", "Dozing off")
        case .sit: pick("座っている", "Sitting")
        case .sleep: pick("眠っている", "Sleeping")
        case .stretch: pick("伸びをしている", "Stretching")
        case .joy: pick("ごきげん", "In a good mood")
        case .goToEdge: pick("画面の端へ向かっている", "Heading to the screen edge")
        case .jumpDown: pick("飛び降りようとしている", "About to jump down")
        case .climb: pick("よじ登っている", "Climbing")
        case .hang: pick("ぶら下がっている", "Hanging")
        case .crossScreen: pick("隣の画面へお出かけ中", "Heading over to the other screen")
        case .playBall: pick("ボールで遊んでいる", "Playing with a ball")
        case .jumpUp: pick("窓に跳び乗ろうとしている", "About to hop onto a window")
        case .rest: pick("ひと休みしている", "Taking a break")
        case .interact: pick("置いてある物を見に行っている", "Checking out something nearby")
        case .eat: pick("ごはんを食べている", "Eating")
        case .prepareMeal: pick("ごはんの用意をしている", "Getting a meal ready")
        case .nap: pick("お昼寝中", "Taking a nap")
        case .wakeUp: pick("起きたところ", "Just woke up")
        case .groom: pick("身支度をしている", "Getting ready for the day")
        case .react: pick("反応している", "Reacting")
        case .dragged: pick("つままれている", "Being carried")
        case .falling: pick("落ちている", "Falling")
        }
    }

    /// 置く物の名前
    func objectName(_ k: ObjectKind) -> String {
        if let f = k.food { return pick(f.nameJa, f.nameEn) }
        return k == .desk ? pick("机", "Desk") : pick("椅子", "Chair")
    }

    /// 生活の出来事に合わせた鈴のひとこと（nil なら何も言わない）
    func lifeNoticeText(_ n: MascotSimulation.LifeNotice) -> String? {
        switch n {
        case .goingToSleep: pick("そろそろ寝ますね。おやすみなさい…", "Time for bed. Good night…")
        case .wokeUp: pick("ふぁ…おはようございます！", "Yawn… Good morning!")
        case .grooming: pick("身支度しなきゃ", "Let me get ready")
        case .napping: pick("ちょっとだけ、お昼寝…", "Just a little nap…")
        case .preparing(let k): k.food?.isSnack == true ? pick("おやつにしようかな♪", "Snack time♪") : pick("ごはんの用意をしますね", "Let me get a meal ready")
        case .startedEating: pick("いただきます！", "Let's eat!")
        case .ate(_, let favorite): favorite ? pick("おいしかった〜！ごちそうさまでした♪", "That was delicious! Thank you♪") : pick("ごちそうさまでした", "Thanks for the meal")
        case .skippedMeal(let e): e == .snack ? pick("おやつは…まだいいかな", "No snack for me yet") : pick("まだお腹いっぱいです", "I'm still full")
        case .mealInterrupted: pick("あっ、まだ食べてたのに…", "Hey, I was still eating…")
        case .foundFood(let k, let favorite): favorite ? pick("わぁ、\(objectName(k))！", "Wow, \(objectName(k))!") : pick("あ、\(objectName(k))だ", "Oh, \(objectName(k))")
        }
    }
}
