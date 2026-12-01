import CoreGraphics
import Foundation

/// 生活の用事（ActivityPlanner の判断結果）。決まった台本ではなく、時刻・状態・周りの物から毎回判断する。
public enum LifeIntent: Equatable, Sendable {
    /// 夜の睡眠
    case sleepNight
    /// 身支度
    case groom
    /// 置いてある食べ物を食べる（slot は食事の予定。予定外なら nil）
    case eat(foodID: Int, slot: LifeEvent?)
    /// 食べ物がないので自分で用意してから食べる
    case prepareMeal(ObjectKind, slot: LifeEvent?)
    /// 食事の時間だが、お腹がいっぱいなので食べない
    case skipMeal(LifeEvent)
    case nap
    /// 食後などに座って休む
    case rest

    /// 今していることを切り上げてでも始める用事か
    public var isUrgent: Bool {
        switch self {
        case .sleepNight, .eat, .prepareMeal, .skipMeal: true
        default: false
        }
    }
}

/// 判断に使う状況
public struct LifeContext {
    public var minute: Double
    public var state: LifeState
    public var schedule: DaySchedule
    /// 今日すでに済ませた予定（食事・身支度など）
    public var done: Set<LifeEvent>
    public var napsToday: Int
    /// 歩いて行ける食べ物（id・種類・距離）
    public var foods: [(id: Int, info: FoodInfo, distance: CGFloat)]
    /// 夜中に起こされてから、まだ眠りに戻らない
    public var stayAwake: Bool
    /// 食べ終わったばかり
    public var justAte: Bool

    public init(minute: Double, state: LifeState, schedule: DaySchedule, done: Set<LifeEvent> = [], napsToday: Int = 0,
                foods: [(id: Int, info: FoodInfo, distance: CGFloat)] = [], stayAwake: Bool = false, justAte: Bool = false) {
        self.minute = minute; self.state = state; self.schedule = schedule; self.done = done; self.napsToday = napsToday
        self.foods = foods; self.stayAwake = stayAwake; self.justAte = justAte
    }
}

/// 生活の判断（ルールと数値による）。ここで何も返さなければ、ふだんの行動（BehaviorPlanner）から選ぶ。
/// Windows 版 `LifePlanner.cs` と同じ内容。
public struct LifePlanner: Sendable {
    /// 食事の時間に食べる空腹度の下限（おやつは低め）
    public var mealHunger: Double = 25
    public var snackHunger: Double = 12
    /// これ以上満腹なら食事の時間でも食べない
    public var fullLimit: Double = 75
    /// 予定外でも食べる空腹度
    public var spontaneousHunger: Double = 60
    /// 我慢できずに自分で何か用意する空腹度
    public var starvingHunger: Double = 85

    public init() {}

    public func decide<G: RandomNumberGenerator>(_ c: LifeContext, rng: inout G) -> LifeIntent? {
        let m = c.minute, s = c.state, sch = c.schedule
        // 1. 夜は眠る（起こされた直後を除く）。とても眠ければ少し早めに
        if !c.stayAwake && (sch.isBedtime(minute: m) || (m >= sch[.bedtime] - 90 && s.sleepiness >= 95)) {
            return .sleepNight
        }
        // 2. 朝の身支度
        if !c.done.contains(.groom) && m >= sch[.groom] && m < sch[.free] { return .groom }
        // 3. 食事の時間
        for slot in [LifeEvent.breakfast, .lunch, .snack, .dinner] where !c.done.contains(slot) && sch.inMealWindow(slot, minute: m) {
            let need = slot == .snack ? snackHunger : mealHunger
            guard s.hunger >= need && s.fullness < fullLimit else { return .skipMeal(slot) }
            if let f = bestFood(c.foods, slot: slot, rng: &rng) { return .eat(foodID: f, slot: slot) }
            return .prepareMeal(dish(for: slot, rng: &rng), slot: slot)
        }
        // 4. 予定外：お腹が空いていて食べ物があれば食べる。大好物なら少し空いていれば食べる
        if let f = c.foods.filter({ wantsOffSchedule($0.info, s) }).min(by: { score($0.info, $0.distance, nil) > score($1.info, $1.distance, nil) }) {
            return .eat(foodID: f.id, slot: nil)
        }
        if s.hunger >= starvingHunger && s.fullness < 30 { return .prepareMeal(.rice, slot: nil) }
        // 5. 食後は休む
        if c.justAte { return .rest }
        // 6. 昼寝：昼過ぎに眠い・疲れていれば。昼間でもとても眠ければ
        if m >= sch[.afternoon] && m < sch[.snack] && c.napsToday == 0 && (s.sleepiness >= 40 || s.energy <= 40) { return .nap }
        if m >= sch[.free] && m < sch[.evening] && c.napsToday < 2 && (s.sleepiness >= 80 || s.energy <= 15) { return .nap }
        return nil
    }

    func wantsOffSchedule(_ f: FoodInfo, _ s: LifeState) -> Bool {
        (s.hunger >= spontaneousHunger && s.fullness < 60) || (f.isFavorite && s.hunger >= 30 && s.fullness < 50)
            || (f.kind == .drink && s.hunger >= 20 && s.fullness < 40)
    }

    /// 食べ物の選び方：好き度・お腹の具合・その時間に合うか・近さ
    func score(_ f: FoodInfo, _ distance: CGFloat, _ slot: LifeEvent?) -> Double {
        var v = f.liking * 0.5 - Double(distance) / 40
        switch slot {
        case .snack?: v += f.isSnack ? 40 : -20
        case .breakfast?: v += f.kind == .rice || f.kind == .drink ? 15 : 0
        case .lunch?, .dinner?: v += f.isSnack ? -25 : f.hungerRecovery * 0.4
        default: break
        }
        return v
    }

    func bestFood<G: RandomNumberGenerator>(_ foods: [(id: Int, info: FoodInfo, distance: CGFloat)], slot: LifeEvent, rng: inout G) -> Int? {
        // ほとんど同点なら少しばらつかせる
        foods.map { ($0.id, score($0.info, $0.distance, slot) + Double.random(in: 0...6, using: &rng)) }
            .max { $0.1 < $1.1 }?.0
    }

    /// 自分で用意する料理
    func dish<G: RandomNumberGenerator>(for slot: LifeEvent, rng: inout G) -> ObjectKind {
        let options: [ObjectKind] = switch slot {
        case .breakfast: [.rice]
        case .snack: [.cake, .drink]
        case .dinner: [.sushi, .meat, .meat, .rice]
        default: [.rice, .meat, .sushi]
        }
        return options[Int.random(in: 0..<options.count, using: &rng)]
    }
}
