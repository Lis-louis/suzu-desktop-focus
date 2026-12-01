import Foundation

/// 鈴の生活状態（LifeStateManager）。どれも 0〜100。
/// 感情エンジン（将来）とは分けてあり、こちらは体の状態と気分の「数値」だけを持つ。
/// 感情エンジンを作るときは、この値を読んで表情や台詞を決めればよい。Windows 版 `LifeState.cs` と同じ内容。
public struct LifeState: Codable, Equatable, Sendable {
    /// 空腹度（高いほどお腹が空いている）
    public var hunger: Double = 35
    /// 満腹度（食べた直後に高く、時間で下がる）
    public var fullness: Double = 30
    /// 体力
    public var energy: Double = 85
    /// 眠気
    public var sleepiness: Double = 10
    /// 機嫌
    public var mood: Double = 70
    /// 好奇心
    public var curiosity: Double = 50

    public init() {}

    public init(hunger: Double, fullness: Double, energy: Double, sleepiness: Double, mood: Double, curiosity: Double) {
        self.hunger = hunger; self.fullness = fullness; self.energy = energy
        self.sleepiness = sleepiness; self.mood = mood; self.curiosity = curiosity
        clamp()
    }

    public mutating func clamp() {
        func c(_ v: inout Double) { v = v.isFinite ? min(max(v, 0), 100) : 50 }
        c(&hunger); c(&fullness); c(&energy); c(&sleepiness); c(&mood); c(&curiosity)
    }

    /// 時間経過（仮想の時間 hours）。kind は今の過ごし方。
    public mutating func update(hours h: Double, kind: LifeActivityKind, rates r: LifeRates) {
        guard h > 0 else { return }
        let asleep = kind == .sleeping || kind == .napping
        hunger += (asleep ? r.hungerAsleep : r.hungerAwake) * h
        fullness -= r.fullnessDecay * h
        switch kind {
        case .active:   energy += r.energyActive * h; sleepiness += r.sleepinessAwake * h
        case .light:    energy += r.energyLight * h; sleepiness += r.sleepinessAwake * h
        case .resting:  energy += r.energyRest * h; sleepiness += r.sleepinessRest * h
        case .eating:   energy += r.energyRest * h; sleepiness += r.sleepinessAwake * h
        case .sleeping: energy += r.energySleep * h; sleepiness += r.sleepinessSleep * h
        case .napping:  energy += r.energyNap * h; sleepiness += r.sleepinessNap * h
        }
        // 機嫌：ふだんの値へゆっくり戻る。休む・遊ぶと上がり、お腹が空きすぎ・眠すぎると下がる
        mood += (r.moodBaseline - mood) * min(1, r.moodDrift * h / 100)
        if kind == .resting || kind == .napping { mood += r.moodRest * h }
        if kind == .active { mood += r.moodActive * h }
        if hunger > 70 { mood += r.moodHungry * h }
        if sleepiness > 75 && !asleep { mood += r.moodSleepy * h }
        // 好奇心：じっとしているとたまり、動き回ると満たされる
        switch kind {
        case .active: curiosity += r.curiosityExplore * h
        case .sleeping, .napping: curiosity += r.curiosityIdle * 0.3 * h
        default: curiosity += r.curiosityIdle * h
        }
        clamp()
    }

    /// 食べ物を 1 人前食べた
    public mutating func eat(_ food: FoodInfo, rates r: LifeRates) {
        hunger -= food.hungerRecovery
        fullness += food.hungerRecovery * r.fullnessPerRecovery
        mood += food.liking / 100 * r.moodPerLikedMeal
        energy += food.hungerRecovery * r.energyPerRecovery
        clamp()
    }

    /// 0〜1 に直した体力（既存の行動選択で使う）
    public var energyRatio: Double { energy / 100 }
}

/// 状態の変わり方を決める、今の過ごし方
public enum LifeActivityKind: Sendable {
    /// 歩く・遊ぶなど
    case active
    /// 立っている・見回すなど
    case light
    /// 座る・休む
    case resting
    case eating
    /// 夜の睡眠
    case sleeping
    /// 昼寝・うたた寝
    case napping
}

/// 状態の変化量（仮想の 1 時間あたり）。数値の調整はここに集約する。
public struct LifeRates: Codable, Equatable, Sendable {
    public var hungerAwake = 8.0
    public var hungerAsleep = 2.0
    public var fullnessDecay = 9.0
    public var energyActive = -7.0
    public var energyLight = -3.0
    public var energyRest = 4.0
    public var energySleep = 9.5
    public var energyNap = 25.0
    public var sleepinessAwake = 5.0
    public var sleepinessRest = 2.0
    public var sleepinessSleep = -11.0
    public var sleepinessNap = -35.0
    /// 機嫌のふだんの値と、そこへ戻る速さ（%/時）
    public var moodBaseline = 65.0
    public var moodDrift = 4.0
    public var moodRest = 5.0
    public var moodActive = 3.0
    public var moodHungry = -6.0
    public var moodSleepy = -4.0
    public var curiosityIdle = 6.0
    public var curiosityExplore = -10.0
    /// 食べたとき：空腹の回復量に対する満腹度・体力の増え方、好き度 100 の食べ物での機嫌の上がり方
    public var fullnessPerRecovery = 0.9
    public var energyPerRecovery = 0.1
    public var moodPerLikedMeal = 10.0

    public init() {}
    public static let standard = LifeRates()
}
