import Foundation

/// 鈴の「今やっていること」。自律行動として選ばれるものと、外部要因によるものがある。
public enum Activity: String, CaseIterable, Sendable {
    // 自律行動
    case idle, walk, lookAround, turnAway, doze, sit, sleep, stretch, joy, goToEdge, jumpDown, climb, hang, crossScreen
    // ボールを追いかけて蹴る（ボールがなければ自分で出してくる）
    case playBall
    // 上にある窓（ウィンドウの上端）へ跳び乗る
    case jumpUp
    // 生活の行動：座って休む・置いてある物を見に行く（ふだんの抽選でも選ばれる）
    case rest, interact
    // 生活の行動：生活の判断（LifePlanner）が始める
    case eat, prepareMeal, nap, wakeUp, groom
    // 外部要因（自律選択されない）
    case react, dragged, falling

    public static let autonomous: [Activity] = [.idle, .walk, .lookAround, .turnAway, .doze, .sit, .sleep,
                                                .stretch, .joy, .goToEdge, .jumpDown, .climb, .hang, .crossScreen, .playBall, .jumpUp,
                                                .rest, .interact]

    /// 生活の用事のために切り上げてよい行動
    public var isInterruptibleByLife: Bool {
        [.idle, .walk, .lookAround, .turnAway, .doze, .sit, .stretch, .joy, .goToEdge, .rest, .interact].contains(self)
    }

    /// 生活状態の変わり方
    public var lifeKind: LifeActivityKind {
        switch self {
        case .walk, .goToEdge, .jumpDown, .climb, .hang, .crossScreen, .playBall, .jumpUp, .interact: .active
        case .sit, .rest: .resting
        case .eat: .eating
        case .sleep: .sleeping
        case .nap, .doze: .napping
        default: .light
        }
    }
}

/// 行動の発生条件・確率・継続時間の定義。数値調整はここに集約する。
public struct BehaviorSpec: Sendable {
    public enum Placement: Sendable { case anywhere, screenFloor, windowTop }
    public var activity: Activity
    /// この行動に必要な画像素材のポーズ
    public var pose: Pose
    public var weight: Double
    public var duration: ClosedRange<Double>
    public var cooldown: Double
    public var placement: Placement
    /// 画像素材がないと選ばない（生活の行動は近いポーズで代用できるので false）
    public var needsAsset: Bool = true

    public static let defaults: [BehaviorSpec] = [
        .init(activity: .idle,       pose: .stand,   weight: 30, duration: 3...8,    cooldown: 0,   placement: .anywhere),
        .init(activity: .walk,       pose: .walk,    weight: 26, duration: 4...20,   cooldown: 0,   placement: .anywhere),
        .init(activity: .lookAround, pose: .stand,   weight: 10, duration: 4...7,    cooldown: 10,  placement: .anywhere),
        .init(activity: .turnAway,   pose: .stand,   weight: 3,  duration: 3...6,    cooldown: 40,  placement: .anywhere),
        .init(activity: .doze,       pose: .stand,   weight: 0,  duration: 6...15,   cooldown: 30,  placement: .anywhere),
        .init(activity: .sit,        pose: .sit,     weight: 12, duration: 15...40,  cooldown: 20,  placement: .anywhere),
        .init(activity: .sleep,      pose: .sleep,   weight: 0,  duration: 40...150, cooldown: 300, placement: .anywhere),
        .init(activity: .stretch,    pose: .stretch, weight: 4,  duration: 2.5...3.5, cooldown: 60, placement: .anywhere),
        .init(activity: .joy,        pose: .joy,     weight: 3,  duration: 2...3,    cooldown: 45,  placement: .anywhere),
        .init(activity: .goToEdge,   pose: .walk,    weight: 4,  duration: 30...30,  cooldown: 60,  placement: .screenFloor),
        .init(activity: .jumpDown,   pose: .walk,    weight: 5,  duration: 30...30,  cooldown: 30,  placement: .windowTop),
        .init(activity: .climb,      pose: .climb,   weight: 3,  duration: 8...20,   cooldown: 120, placement: .screenFloor),
        .init(activity: .hang,       pose: .hang,    weight: 4,  duration: 6...15,   cooldown: 90,  placement: .windowTop),
        // 隣のディスプレイへお出かけ（画面が 2 枚以上つながっているときだけ）
        .init(activity: .crossScreen, pose: .walk,   weight: 6,  duration: 90...90,  cooldown: 90,  placement: .screenFloor),
        // ボール遊び（設定でオフにできる）
        .init(activity: .playBall,   pose: .walk,    weight: 7,  duration: 25...50,  cooldown: 150, placement: .anywhere),
        // 窓へ跳び乗る（跳び乗れる窓があるときだけ）
        .init(activity: .jumpUp,     pose: .walk,    weight: 8,  duration: 30...30,  cooldown: 25,  placement: .anywhere),
        // 生活の行動（生活リズムがオンのときだけ。重みは状態で決まる）
        .init(activity: .rest,       pose: .rest,    weight: 0,  duration: 20...45,  cooldown: 40,  placement: .anywhere, needsAsset: false),
        .init(activity: .interact,   pose: .interested, weight: 0, duration: 25...25, cooldown: 30, placement: .anywhere, needsAsset: false),
    ]
}

/// 行動選択に使う状況
public struct BehaviorContext {
    public var energy: Double          // 0(眠い)...1(元気)
    public var hour: Int               // 0...23
    public var onWindow: Bool
    /// 今いる画面の左右どちらかに、歩いて行ける隣の画面がある
    public var canCrossScreen: Bool
    /// ボール遊びをしてよい（設定でオン）
    public var canPlayBall: Bool
    /// 跳び乗れる窓が近くにある
    public var canJumpUp: Bool
    public var last: Activity?
    public var available: (BehaviorSpec) -> Bool
    /// 生活リズムがオン（夜の睡眠は予定で決まるので、抽選では眠らない）
    public var life: Bool = false
    /// 機嫌・好奇心（0〜1）
    public var mood: Double = 0.65
    public var curiosity: Double = 0.5
    /// 見に行ける物（家具・食べ物）がある
    public var hasObjects = false

    public init(energy: Double, hour: Int, onWindow: Bool, canCrossScreen: Bool = false, canPlayBall: Bool = false,
                canJumpUp: Bool = false, last: Activity?, available: @escaping (BehaviorSpec) -> Bool) {
        self.energy = energy; self.hour = hour; self.onWindow = onWindow; self.canCrossScreen = canCrossScreen
        self.canPlayBall = canPlayBall; self.canJumpUp = canJumpUp
        self.last = last; self.available = available
    }
}

/// 重み付き抽選＋状況補正＋クールダウンで、完全なランダムにならない行動選択を行う。
public struct BehaviorPlanner: Sendable {
    public var specs: [BehaviorSpec]
    public var cooldownUntil: [Activity: Double] = [:]

    public init(specs: [BehaviorSpec] = BehaviorSpec.defaults) { self.specs = specs }

    public func spec(_ a: Activity) -> BehaviorSpec? { specs.first { $0.activity == a } }

    public func weight(of s: BehaviorSpec, in ctx: BehaviorContext, now: Double) -> Double {
        guard !s.needsAsset || ctx.available(s) else { return 0 }
        if let until = cooldownUntil[s.activity], until > now { return 0 }
        switch s.placement {
        case .screenFloor where ctx.onWindow: return 0
        case .windowTop where !ctx.onWindow: return 0
        default: break
        }
        if s.activity == .crossScreen && !ctx.canCrossScreen { return 0 }
        if s.activity == .playBall && !ctx.canPlayBall { return 0 }
        if s.activity == .jumpUp && !ctx.canJumpUp { return 0 }
        if (s.activity == .rest || s.activity == .interact) && !ctx.life { return 0 }
        if s.activity == .interact && !ctx.hasObjects { return 0 }
        let tired = 1 - ctx.energy
        let night = ctx.hour < 6 || ctx.hour >= 23
        let morning = (6..<10).contains(ctx.hour)
        var w = s.weight
        switch s.activity {
        case .doze:  w += 30 * tired * tired + (night ? 8 : 0)
        case .sleep: w += 50 * pow(tired, 3) + (night ? 15 : 0)
        case .walk, .goToEdge, .crossScreen, .jumpUp: w *= (0.4 + ctx.energy) * (night ? 0.6 : 1)
        case .sit:   w *= ctx.onWindow ? 2.5 : 1; w *= 1 + tired
        case .stretch:
            if morning { w *= 2 }
            if ctx.last == .sleep || ctx.last == .sit || ctx.last == .doze { w *= 5 }
        case .joy:   w *= 0.5 + ctx.energy
        // 元気なときほど遊ぶ。夜はあまり遊ばない
        case .playBall: w *= ctx.energy * ctx.energy * 2 * (night ? 0.3 : 1)
        default: break
        }
        // 生活リズムがオンのとき：眠るのは予定（夜）と昼寝だけ。夜の自由時間はのんびり、好奇心が強いと動き回る
        if ctx.life {
            let evening = (20..<22).contains(ctx.hour)
            switch s.activity {
            case .sleep: return 0
            case .rest: w += 4 + 20 * tired * tired + 10 * (1 - ctx.mood); if evening { w *= 1.5 }
            case .interact: w += 3 + 10 * ctx.curiosity
            case .walk, .lookAround, .crossScreen, .jumpUp: w *= 0.7 + ctx.curiosity * 0.6
            case .sit: if evening { w *= 1.5 }
            default: break
            }
        }
        // 同じ行動の連続や歩きっぱなしを避ける
        if ctx.last == s.activity { w *= s.activity == .idle ? 0.6 : 0.3 }
        if ctx.last == .walk && s.activity == .idle { w *= 1.5 }
        return max(0, w)
    }

    public mutating func choose<G: RandomNumberGenerator>(in ctx: BehaviorContext, now: Double, rng: inout G) -> (Activity, Double) {
        let weighted = specs.map { ($0, weight(of: $0, in: ctx, now: now)) }.filter { $0.1 > 0 }
        let total = weighted.reduce(0) { $0 + $1.1 }
        guard total > 0 else { return (.idle, 5) }
        var r = Double.random(in: 0..<total, using: &rng)
        for (s, w) in weighted {
            if r < w {
                if s.cooldown > 0 { cooldownUntil[s.activity] = now + s.cooldown }
                return (s.activity, Double.random(in: s.duration, using: &rng))
            }
            r -= w
        }
        let s = weighted.last!.0
        return (s.activity, s.duration.lowerBound)
    }
}

/// テスト可能な決定的乱数
public struct SplitMix64: RandomNumberGenerator, Sendable {
    var state: UInt64
    public init(seed: UInt64) { state = seed }
    public mutating func next() -> UInt64 {
        state &+= 0x9E3779B97F4A7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58476D1CE4E5B9
        z = (z ^ (z >> 27)) &* 0x94D049BB133111EB
        return z ^ (z >> 31)
    }
}
