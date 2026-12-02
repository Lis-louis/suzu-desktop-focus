import CoreGraphics
import Foundation

/// 鈴の状態（行動・物理・表情）を進める中核。AppKit に依存せず、テストから直接動かせる。
/// position は「両足の中心」をグローバル Cocoa 座標で表す。
public final class MascotSimulation {
    public struct Config: Sendable {
        public var walkSpeed: CGFloat = 42
        public var climbSpeed: CGFloat = 28
        public var gravity: CGFloat = 2200
        public var maxFallSpeed: CGFloat = 1800
        public var bodyHeight: CGFloat = 180
        public var bodyWidth: CGFloat = 70
        /// 素材がない行動も立ち姿＋吹き出しで試す（開発用）
        public var allowPlaceholders = false
        /// 自律行動を止める
        public var paused = false
        /// ボール遊びをする（ときどき自分でボールを出して遊ぶ）
        public var allowBallPlay = true
        /// 生活リズム（食事・睡眠・昼寝など）に従って過ごす（アプリの設定では既定でオン）
        public var lifeEnabled = false
        /// 昼寝の長さ（現実の秒）
        public var napDuration: ClosedRange<Double> = 60...180
        /// 夜中に起こされてから眠りに戻るまでの秒数
        public var stayAwakeAfterWaking: Double = 25
        public init() {}
    }

    /// 食事の段階
    public enum MealPhase: Equatable, Sendable { case approach, sitDown, eating, finished }

    /// 生活の出来事（App 層が吹き出しを出すのに使う）
    public enum LifeNotice: Equatable, Sendable {
        case goingToSleep, wokeUp, napping, grooming
        case preparing(ObjectKind)
        case startedEating(ObjectKind)
        case ate(ObjectKind, favorite: Bool)
        case skippedMeal(LifeEvent)
        case mealInterrupted
        case foundFood(ObjectKind, favorite: Bool)
    }

    private struct MealSession {
        var foodID: Int
        var token: Int
        var slot: LifeEvent?
        var phase: MealPhase = .approach
        var phaseLeft: Double = 0
        var eatLeft: Double = 0
        var biting = true
        var seat: Seat
    }

    public enum Motion: Equatable, Sendable {
        case grounded(Floor)
        case falling(CGVector)
        case dragged
        case climbing(Wall, targetY: CGFloat)
        case hanging(Floor, side: Wall.Side)
    }

    public struct Snapshot: Equatable, Sendable {
        public var position: CGPoint
        public var pose: Pose
        public var facing: Facing
        public var emote: Emote
        public var activity: Activity
        /// 歩行の上下揺れ（pt）
        public var bobOffset: CGFloat
    }

    public var config: Config
    public var catalog: SpriteCatalog
    public private(set) var position: CGPoint = .zero
    public private(set) var motion: Motion = .falling(.zero)
    public private(set) var activity: Activity = .idle
    public private(set) var facing: Facing = .front
    /// 元気度（0〜1）。生活リズムがオンのときは生活状態の体力
    public var energy: Double { config.lifeEnabled ? life.state.energyRatio : baseEnergy }
    private var baseEnergy: Double = 0.8
    public private(set) var terrain: Terrain = .empty
    /// 生活リズムがオフのときの時刻（オンのときは生活時計の時刻を使う）
    public var hourProvider: () -> Int = { Calendar.current.component(.hour, from: Date()) }
    /// 生活（時計・状態・家具と食べ物）
    public let life: LifeSystem
    public var world: WorldObjects { life.world }
    /// 食事中ならその段階
    public var mealPhase: MealPhase? { meal?.phase }
    /// 食べている食べ物
    public var mealFoodID: Int? { meal?.foodID }
    /// 夜の睡眠中
    public private(set) var sleepingAtNight = false
    /// 今出ているボール（App 層が出し入れする）。step で一緒に動かす。
    public var ball: Ball?
    /// ボール遊びを始めたがボールがない（App 層がボールを出す合図）
    public var wantsBall: Bool {
        guard activity == .playBall, ball == nil, case .grounded = motion else { return false }
        return true
    }
    /// これまでに蹴った回数（表示・テスト用）
    public private(set) var kicks = 0

    private var planner = BehaviorPlanner()
    private var rng: SplitMix64
    private var clock: Double = 0
    private var timeLeft: Double = 2
    private var lastActivity: Activity?
    private var targetX: CGFloat?
    private var reactionPose: Pose = .surprise
    private var reactionEmote: Emote = .surprise
    private var lookTimer: Double = 0
    private var walkDistance: CGFloat = 0
    private var mouse: CGPoint?
    private var hoverTime: Double = 0
    private var transientEmote: (Emote, Double)?
    private var kickCooldown: Double = 0
    /// 跳び乗る先の窓と着地点
    private var jumpTarget: (floor: Floor, landX: CGFloat)?
    private var running = false
    // 生活
    private var meal: MealSession?
    private var mealToken = 0
    private var lifeCheckTimer: Double = 1
    private var stayAwakeUntil: Double = -1
    private var justAte = false
    private var pendingDish: (kind: ObjectKind, slot: LifeEvent?)?
    private var interactTarget: Int?
    private var interactLooking = false
    private var walkingNow = false
    private var notices: [LifeNotice] = []

    public init(config: Config = Config(), catalog: SpriteCatalog, seed: UInt64 = UInt64(Date().timeIntervalSince1970),
                life: LifeSystem? = nil) {
        self.config = config
        self.catalog = catalog
        self.rng = SplitMix64(seed: seed)
        self.life = life ?? LifeSystem(seed: seed)
        self.life.world.bodyHeight = config.bodyHeight
    }

    /// たまった生活の出来事を取り出す
    public func drainNotices() -> [LifeNotice] {
        defer { notices.removeAll() }
        return notices
    }

    private func notice(_ n: LifeNotice) {
        notices.append(n)
        if notices.count > 10 { notices.removeFirst() }
    }

    // MARK: - 外部入力

    public func place(at p: CGPoint) {
        position = p
        if let f = terrain.floor(below: p), abs(f.y - p.y) < 2 {
            position.y = f.y
            motion = .grounded(f)
        } else {
            motion = .falling(.zero)
            activity = .falling
        }
    }

    public func updateTerrain(_ new: Terrain) {
        let old = terrain
        terrain = new
        // 画面の床の高さが変わった（Dock・タスクバーが出た・隠れた、全画面になった）ら、ボールと家具も一緒に動かす
        if Self.screenFloorsChanged(old, new) {
            ball?.followScreenFloor(from: old, to: new)
            if !old.floors.isEmpty { world.resnap(terrain: new) }
        }
        switch motion {
        case .grounded(let f), .hanging(let f, _):
            if let nf = follow(f, old: old) {
                switch motion {
                case .hanging(_, let side):
                    position.x = side == .left ? nf.minX : nf.maxX
                    position.y = nf.y - config.bodyHeight * 0.85
                    motion = .hanging(nf, side: side)
                default:
                    motion = .grounded(nf)
                }
            } else {
                startFalling(.zero)
            }
        case .climbing(let w, let ty):
            if let nw = new.walls.first(where: { $0.owner == w.owner && $0.side == w.side }) {
                position.x = nw.x + (w.side == .left ? config.bodyWidth / 2 : -config.bodyWidth / 2)
                motion = .climbing(nw, targetY: min(ty, nw.maxY - config.bodyHeight))
            } else { startFalling(.zero) }
        case .falling, .dragged:
            break
        }
        // 落下中（隣の画面へ跳び移っている途中を含む）は着地か step 側の救済に任せる
        let airborne: Bool = { if case .falling = motion { return true } else { return false } }()
        if terrain.screens.isEmpty == false, terrain.screen(containing: position) == nil, motion != .dragged, !airborne {
            rescue()
        }
    }

    static func screenFloorsChanged(_ a: Terrain, _ b: Terrain) -> Bool {
        func screenFloors(_ t: Terrain) -> [Floor] { t.floors.filter { if case .screen = $0.owner { return true } else { return false } } }
        return screenFloors(a) != screenFloors(b)
    }

    /// 足場が動いた・消えたときの追従。見つからなければ nil（＝落下）。
    private func follow(_ f: Floor, old: Terrain) -> Floor? {
        switch f.owner {
        case .screen:
            guard let nf = terrain.floors.first(where: { $0.owner == f.owner }) else { return nil }
            position.y = nf.y
            position.x = min(max(position.x, nf.minX), nf.maxX)
            return nf
        case .window(let id):
            guard let oldFrame = old.windowFrames[id], let newFrame = terrain.windowFrames[id] else {
                // 初回など旧情報がない場合は同じ高さで探す
                return terrain.floor(at: position.x, y: position.y, tolerance: 2)
            }
            let nx = position.x + (newFrame.minX - oldFrame.minX)
            guard let nf = terrain.floors.first(where: { $0.owner == f.owner && $0.contains(x: nx) }) else { return nil }
            position.x = nx
            if case .hanging = motion {} else { position.y = nf.y }
            targetX = targetX.map { $0 + (newFrame.minX - oldFrame.minX) }
            return nf
        }
    }

    public func observeMouse(_ p: CGPoint?) { mouse = p }

    /// クリック
    public func poke() {
        if activity == .dragged || activity == .falling { return }
        // 食事中にクリックされたら中断する（食べ物は残る）
        if activity == .eat || activity == .prepareMeal {
            if meal != nil { notice(.mealInterrupted) }
            react(pose: .surprise, emote: .surprise, duration: 1.4)
            return
        }
        if [.sleep, .doze, .nap].contains(activity) {
            if config.lifeEnabled {
                // 起こされた：夜ならしばらく起きていて、また眠る
                if sleepingAtNight { stayAwakeUntil = clock + config.stayAwakeAfterWaking }
                life.state.mood = max(0, life.state.mood - 3)
            }
            react(pose: .surprise, emote: .surprise, duration: 1.6)
            baseEnergy = min(1, baseEnergy + 0.15)
            return
        }
        let options: [(Pose, Emote)] = [(.joy, .joy), (.surprise, .surprise), (.joy, .heart), (.troubled, .question)]
        let o = options[Int.random(in: 0..<options.count, using: &rng)]
        react(pose: o.0, emote: o.1, duration: 1.8)
    }

    public func react(pose: Pose, emote: Emote, duration: Double) {
        guard case .grounded = motion else { showEmote(emote, for: duration); return }
        reactionPose = pose; reactionEmote = emote
        setActivity(.react, duration: duration)
        facing = .front
    }

    public func showEmote(_ e: Emote, for seconds: Double) { transientEmote = (e, seconds) }

    /// ボールが投げられた・出てきたことに気付いて、遊び始める
    public func noticeBall() {
        guard config.allowBallPlay, !config.paused, ball != nil, case .grounded = motion else { return }
        if [.sleep, .nap, .eat, .prepareMeal, .wakeUp, .playBall, .dragged, .falling].contains(activity) { return }
        setActivity(.playBall, duration: Double.random(in: 30...60, using: &rng))
        kickCooldown = 0.4
        showEmote(.joy, for: 1.5)
    }

    public func beginDrag() {
        if meal != nil { notice(.mealInterrupted) }
        if sleepingAtNight { stayAwakeUntil = clock + config.stayAwakeAfterWaking }
        leaveActivity(for: .dragged)
        motion = .dragged
        activity = .dragged
        facing = .front
    }

    public func drag(to p: CGPoint) {
        guard motion == .dragged else { return }
        position = p
    }

    public func endDrag(velocity: CGVector) {
        guard motion == .dragged else { return }
        let v = CGVector(dx: max(-900, min(900, velocity.dx)), dy: max(-900, min(900, velocity.dy)))
        startFalling(v)
    }

    // MARK: - 時間発展

    public func step(_ dt: Double) {
        let dt = min(dt, 0.1)
        clock += dt
        if let (e, t) = transientEmote { transientEmote = t - dt > 0 ? (e, t - dt) : nil }
        updateEnergy(dt)
        if life.world.bodyHeight != config.bodyHeight { life.world.bodyHeight = config.bodyHeight }
        life.world.step(dt)
        ball?.step(dt, terrain: terrain, gravity: config.gravity)

        switch motion {
        case .dragged:
            return
        case .falling(var v):
            v.dy = max(v.dy - config.gravity * dt, -config.maxFallSpeed)
            v.dx *= pow(0.6, dt)
            let prev = position
            position.x += v.dx * dt
            position.y += v.dy * dt
            clampToScreensHorizontally()
            if v.dy <= 0, let f = landing(from: prev, to: position) {
                position.y = f.y
                motion = .grounded(f)
                let hard = v.dy < -1200
                if hard { react(pose: .surprise, emote: .surprise, duration: 1.2) } else { setActivity(.idle, duration: 1.5) }
            } else {
                motion = .falling(v)
                if let lowest = terrain.floors.map(\.y).min(), position.y < lowest - 400 { rescue() }
            }
            return
        case .climbing(let w, let ty):
            if position.y < ty {
                position.y = min(ty, position.y + config.climbSpeed * dt)
                walkDistance += config.climbSpeed * CGFloat(dt)
            }
            timeLeft -= dt
            if timeLeft <= 0 {
                startFalling(CGVector(dx: w.side == .left ? 120 : -120, dy: 0))
            }
            return
        case .hanging(let f, let side):
            timeLeft -= dt
            if timeLeft <= 0 {
                if Bool.random(using: &rng) {
                    // よじ登って戻る
                    position = CGPoint(x: side == .left ? f.minX + config.bodyWidth / 2 : f.maxX - config.bodyWidth / 2, y: f.y)
                    motion = .grounded(f)
                    setActivity(.idle, duration: 2)
                } else {
                    startFalling(.zero)
                }
            }
            return
        case .grounded(let f):
            stepGrounded(on: f, dt)
        }
    }

    private func stepGrounded(on floor: Floor, _ dt: Double) {
        if activity == .falling || activity == .dragged { setActivity(.idle, duration: 1) }
        timeLeft -= dt
        walkingNow = false
        if checkLifeInterrupt(on: floor, dt) { return }

        switch activity {
        case .walk, .goToEdge, .jumpDown, .climb, .hang, .crossScreen, .jumpUp:
            guard let tx = targetX else { finishActivity(); return }
            let dir: CGFloat = tx > position.x ? 1 : -1
            facing = dir > 0 ? .right : .left
            let stepLen = config.walkSpeed * CGFloat(dt)
            let nx = position.x + dir * stepLen
            walkDistance += stepLen
            // 床の乗り継ぎ（隣接ディスプレイ・同じ高さの足場）
            if !floor.contains(x: nx), activity != .jumpDown {
                if let next = terrain.floor(at: nx, y: floor.y) { motion = .grounded(next) }
                else if activity == .crossScreen, hopToNeighborScreen(from: floor, dir: dir) { return }
                else { position.x = min(max(nx, floor.minX), floor.maxX); arrive(); return }
            }
            if activity == .jumpDown, !floor.contains(x: nx) {
                position.x = nx
                startFalling(CGVector(dx: dir * 140, dy: 260))
                return
            }
            position.x = nx
            if abs(tx - position.x) <= stepLen { position.x = tx; arrive() }
            // 散歩だけは時間切れで途中終了（目的地へ瞬間移動はしない）
            else if activity == .walk && timeLeft <= 0 { finishActivity() }
        case .playBall:
            stepPlayBall(on: floor, dt)
        case .eat:
            stepEat(on: floor, dt)
        case .prepareMeal:
            if timeLeft <= 0 { serveDish(on: floor) }
        case .interact:
            stepInteract(on: floor, dt)
        case .sleep where sleepingAtNight:
            // 朝になったら起きる（生活リズムをオフにしたときも起きる）
            if !config.lifeEnabled || !life.schedule.isBedtime(minute: life.minute) {
                life.markDone(.wakeUp)
                setActivity(.wakeUp, duration: 3)
                facing = .front
                notice(.wokeUp)
            }
        case .nap:
            if timeLeft <= 0 { setActivity(.wakeUp, duration: 2.5); facing = .front }
        case .lookAround:
            lookTimer -= dt
            if lookTimer <= 0 {
                let options = [Facing.front, .right, .left, .back].filter { catalog.has(.stand, facing: $0) && $0 != facing }
                if let f = options.randomElement(using: &rng) { facing = f }
                lookTimer = Double.random(in: 1.0...2.2, using: &rng)
            }
            if timeLeft <= 0 { finishActivity() }
        default:
            if activity == .idle { trackMouse(dt) }
            if timeLeft <= 0 { finishActivity() }
        }
    }

    /// ボールを追いかけ、届いたら蹴る。時間が来たら、ボールが止まったところで終わる。
    private func stepPlayBall(on floor: Floor, _ dt: Double) {
        running = false
        kickCooldown -= dt
        let timeUp = timeLeft <= 0
        guard let b = ball else {
            // App 層がボールを出すのを待つ（出てこなければ時間で終わる）
            if timeUp { finishActivity() }
            return
        }
        let dx = b.position.x - position.x
        let toward: Facing = abs(dx) < config.bodyWidth * 0.3 ? .front : (dx > 0 ? .right : .left)
        if b.held {
            // つかまれている間は見上げて待つ
            facing = catalog.has(.stand, facing: toward) ? toward : .front
            if timeUp { finishActivity() }
            return
        }
        let bottom = b.position.y - b.radius
        let sameLevel = bottom >= position.y - 20 && bottom <= position.y + config.bodyHeight * 0.5
        let reach = config.bodyWidth * 0.45 + b.radius
        let range = reachableRange(from: floor)
        let margin = config.bodyWidth / 2
        let target = min(max(b.position.x, range.lowerBound + margin), max(range.lowerBound + margin, range.upperBound - margin))

        if !timeUp && sameLevel && abs(dx) <= reach && kickCooldown <= 0 {
            kickBall(b, range: range)
        } else if !timeUp && abs(target - position.x) > reach * 0.6 {
            // 小走りで追いかける
            let dir: CGFloat = target > position.x ? 1 : -1
            facing = dir > 0 ? .right : .left
            let stepLen = min(config.walkSpeed * 1.8 * CGFloat(dt), abs(target - position.x))
            var nx = position.x + dir * stepLen
            walkDistance += stepLen
            if !floor.contains(x: nx) {
                if let next = terrain.floor(at: nx, y: floor.y) { motion = .grounded(next) }
                else { nx = min(max(nx, floor.minX), floor.maxX) }
            }
            position.x = nx
            running = true
        } else {
            facing = catalog.has(.stand, facing: toward) ? toward : .front
        }
        // 時間が来たら、ボールが止まるのを見届けて終わる（弾み続けても 10 秒で切り上げる）
        if timeUp && (b.isResting || timeLeft < -10) { finishActivity() }
    }

    private func kickBall(_ b: Ball, range: ClosedRange<CGFloat>) {
        // 広い方へ蹴ることが多い（壁際で蹴り続けないように）
        let dir: CGFloat = Double.random(in: 0..<1, using: &rng) < 0.7
            ? (position.x < (range.lowerBound + range.upperBound) / 2 ? 1 : -1)
            : (Bool.random(using: &rng) ? 1 : -1)
        b.kick(CGVector(dx: dir * CGFloat.random(in: 220...560, using: &rng), dy: CGFloat.random(in: 380...820, using: &rng)))
        facing = dir > 0 ? .right : .left
        kickCooldown = 0.8
        kicks += 1
        if Double.random(in: 0..<1, using: &rng) < 0.35 { showEmote(Bool.random(using: &rng) ? .joy : .heart, for: 1.2) }
    }

    /// 高さの違う隣の画面の床へ跳び移る（下なら飛び降り、上ならジャンプ）。隣がなければ false。
    private func hopToNeighborScreen(from floor: Floor, dir: CGFloat) -> Bool {
        guard case .screen(let id) = floor.owner, let s = terrain.screen(id: id),
              let n = terrain.adjacentScreen(to: s, side: dir > 0 ? .right : .left),
              let nf = terrain.screenFloor(of: n), nf.width > config.bodyWidth * 2 else { return false }
        let inset = config.bodyWidth / 2 + 40
        let landX = dir > 0 ? nf.minX + inset : nf.maxX - inset
        jump(from: floor, toY: nf.y, landX: landX)
        facing = dir > 0 ? .right : .left
        return true
    }

    /// 跳び乗れる窓（今の床より上にあり、歩いて真下まで行けるもの）
    private func jumpUpCandidates(from f: Floor) -> [(floor: Floor, lo: CGFloat, hi: CGFloat)] {
        let range = reachableRange(from: f)
        let margin = config.bodyWidth / 2
        return terrain.floors.compactMap { o in
            guard case .window = o.owner, o.y > f.y + 20, o.y - f.y <= config.bodyHeight * 6,
                  o.width >= config.bodyWidth * 1.5 else { return nil }
            let lo = max(o.minX + margin, range.lowerBound + margin), hi = min(o.maxX - margin, range.upperBound - margin)
            return lo < hi ? (o, lo, hi) : nil
        }
    }

    /// 窓へ跳び乗る（arrive から）。窓が動いた・消えたときは跳ばずに終わる。
    private func jumpUpOntoWindow(from f: Floor) {
        guard let t = jumpTarget,
              let dest = terrain.floors.first(where: { $0.owner == t.floor.owner && $0.contains(x: t.landX) && $0.y > f.y + 20 })
        else { jumpTarget = nil; finishActivity(); return }
        jumpTarget = nil
        facing = t.landX >= position.x ? .right : .left
        jump(from: f, toY: dest.y, landX: t.landX)
    }

    /// 床から跳んで、高さ toY の床の landX に降りる
    private func jump(from floor: Floor, toY: CGFloat, landX: CGFloat) {
        let g = config.gravity
        let rise = toY - floor.y
        var peak = max(rise, 0) + 40           // 床より少し高く跳んでから降りる
        // 画面の上端より上へは行けない（頭がつかえる）ので、跳ぶ高さを抑える
        if let s = terrain.screen(columnContaining: position) {
            peak = min(peak, max(rise + 5, s.visibleFrame.maxY - config.bodyHeight - floor.y))
        }
        // 1 コマずつ進める計算では頂点が理論より少し低くなる（30fps で約 g/60 ぶん）ので、初速を少し足す
        let vy = sqrt(2 * g * peak) + g / 60
        let flight = vy / g + sqrt(2 * (peak - rise) / g)
        // 空中では横速度が 0.6^t で減衰するので、その分を見込んで初速を決める
        let decay = 1 - pow(0.6, flight)
        let vx = (landX - position.x) * CGFloat(-log(0.6)) / CGFloat(max(decay, 0.05))
        startFalling(CGVector(dx: vx, dy: vy))
    }

    /// 歩行の目的地に到着
    private func arrive() {
        guard case .grounded(let f) = motion else { return }
        switch activity {
        case .climb:
            guard let wall = terrain.walls.first(where: {
                abs($0.x - (position.x < (f.minX + f.maxX) / 2 ? f.minX : f.maxX)) < 1 && $0.minY <= f.y + 1
            }) else { finishActivity(); return }
            let top = wall.maxY - config.bodyHeight
            let ty = f.y + CGFloat.random(in: 0.3...0.8, using: &rng) * max(0, top - f.y)
            facing = wall.side == .left ? .left : .right
            motion = .climbing(wall, targetY: ty)
            timeLeft = Double(max(0, ty - f.y) / config.climbSpeed) + Double.random(in: 2...6, using: &rng)
        case .hang:
            guard case .window = f.owner else { finishActivity(); return }
            let side: Wall.Side = position.x - f.minX < f.maxX - position.x ? .left : .right
            position = CGPoint(x: side == .left ? f.minX : f.maxX, y: f.y - config.bodyHeight * 0.85)
            motion = .hanging(f, side: side)
            facing = .front
        case .jumpUp:
            jumpUpOntoWindow(from: f)
        default:
            finishActivity()
        }
    }

    private func trackMouse(_ dt: Double) {
        guard let m = mouse else { hoverTime = 0; return }
        let dx = m.x - position.x, dy = m.y - position.y
        let near = abs(dx) < 260 && dy > -40 && dy < config.bodyHeight + 160
        guard near else { hoverTime = 0; return }
        // 鈴の上にカーソルが留まっていたら気付く
        if abs(dx) < config.bodyWidth / 2 && dy > 0 && dy < config.bodyHeight {
            hoverTime += dt
            if hoverTime > 1.5 && transientEmote == nil { showEmote(energy > 0.4 ? .heart : .question, for: 2); hoverTime = -6 }
        }
        let want: Facing = abs(dx) < config.bodyWidth ? .front : (dx > 0 ? .right : .left)
        if catalog.has(.stand, facing: want) { facing = want }
    }

    private func finishActivity() {
        lastActivity = activity
        // ボール遊びは（投げてもらって始めた場合も）終わったらしばらく休む
        if activity == .playBall, let ps = planner.spec(.playBall) { planner.cooldownUntil[.playBall] = clock + ps.cooldown }
        if config.paused { setActivity(.idle, duration: 3); return }
        guard case .grounded(let f) = motion else { return }
        if config.lifeEnabled, let intent = decideLife(on: f), begin(intent, on: f) { return }
        justAte = false
        let onWindow: Bool = { if case .window = f.owner { return true } else { return false } }()
        let canCross = neighborSides(of: f).isEmpty == false
        var ctx = BehaviorContext(energy: energy, hour: config.lifeEnabled ? life.clock.hour : hourProvider(), onWindow: onWindow,
                                  canCrossScreen: canCross, canPlayBall: config.allowBallPlay,
                                  canJumpUp: !jumpUpCandidates(from: f).isEmpty, last: lastActivity) { [catalog, config] s in
            config.allowPlaceholders || catalog.has(s.pose)
        }
        if config.lifeEnabled {
            ctx.life = true
            ctx.mood = life.state.mood / 100
            ctx.curiosity = life.state.curiosity / 100
            ctx.hasObjects = !interactCandidates(from: f).isEmpty
        }
        let (a, d) = planner.choose(in: ctx, now: clock, rng: &rng)
        setActivity(a, duration: d)
        prepare(a, on: f)
    }

    private func prepare(_ a: Activity, on f: Floor) {
        let range = reachableRange(from: f)
        let margin = config.bodyWidth / 2
        switch a {
        case .walk:
            let maxDist = CGFloat.random(in: 80...420, using: &rng)
            let lo = max(range.lowerBound + margin, position.x - maxDist)
            let hi = min(range.upperBound - margin, position.x + maxDist)
            targetX = lo < hi ? CGFloat.random(in: lo...hi, using: &rng) : nil
        case .goToEdge:
            let toLeft = Bool.random(using: &rng)
            targetX = toLeft ? range.lowerBound + margin : range.upperBound - margin
        case .climb:
            // 近い方の壁へ（隣の画面とつながっている辺には壁がないので、その場合は反対側へ）
            let hasWall = { (x: CGFloat) in self.terrain.walls.contains { abs($0.x - x) < 1 && $0.minY <= f.y + 1 } }
            var toLeft = position.x - range.lowerBound < range.upperBound - position.x
            if !hasWall(toLeft ? range.lowerBound : range.upperBound) { toLeft.toggle() }
            targetX = hasWall(toLeft ? range.lowerBound : range.upperBound)
                ? (toLeft ? range.lowerBound + margin : range.upperBound - margin) : nil
        case .crossScreen:
            targetX = nil
            guard let side = neighborSides(of: f).randomElement(using: &rng),
                  case .screen(let id) = f.owner, let s = terrain.screen(id: id),
                  let n = terrain.adjacentScreen(to: s, side: side), let nf = terrain.screenFloor(of: n) else { break }
            let depth = CGFloat.random(in: 160...480, using: &rng)
            targetX = side == .right ? min(nf.minX + depth, nf.maxX - margin) : max(nf.maxX - depth, nf.minX + margin)
        case .jumpDown:
            let toLeft = position.x - f.minX < f.maxX - position.x
            targetX = toLeft ? f.minX - config.bodyWidth : f.maxX + config.bodyWidth
        case .hang:
            let toLeft = position.x - f.minX < f.maxX - position.x
            targetX = toLeft ? f.minX + margin : f.maxX - margin
        case .turnAway:
            if catalog.has(.stand, facing: .back) { facing = .back }
        case .jumpUp:
            // 窓を 1 つ選び、その真下（少し手前）まで歩いてから跳ぶ
            targetX = nil
            jumpTarget = nil
            guard let c = jumpUpCandidates(from: f).randomElement(using: &rng) else { break }
            let landX = CGFloat.random(in: c.lo...c.hi, using: &rng)
            let side: CGFloat = position.x < landX ? -1 : 1
            targetX = min(max(landX + side * config.bodyWidth * 0.6, range.lowerBound + margin), range.upperBound - margin)
            jumpTarget = (c.floor, landX)
        case .playBall:
            targetX = nil
            kickCooldown = 0.6
            showEmote(.joy, for: 1.5)
        case .interact:
            // 置いてある物（食べ物を優先）を 1 つ選んで、隣まで見に行く
            targetX = nil
            let cands = interactCandidates(from: f)
            let foods = cands.filter(\.kind.isFood)
            guard let o = (foods.isEmpty ? cands : foods).randomElement(using: &rng) else { break }
            let w = o.kind.size(bodyHeight: config.bodyHeight).width
            let side: CGFloat = position.x <= o.position.x ? -1 : 1
            targetX = min(max(o.position.x + side * (w / 2 + config.bodyWidth * 0.5), range.lowerBound + margin), range.upperBound - margin)
            interactTarget = o.id
            interactLooking = false
        case .idle, .sit, .sleep, .doze, .stretch, .joy, .rest:
            facing = .front
        default:
            targetX = nil
        }
        if a == .lookAround { lookTimer = 0 }
    }

    /// スクリーンの床にいるとき、隣の画面がつながっている側
    private func neighborSides(of f: Floor) -> [Wall.Side] {
        guard case .screen(let id) = f.owner, let s = terrain.screen(id: id) else { return [] }
        return [Wall.Side.left, .right].filter { side in
            guard let n = terrain.adjacentScreen(to: s, side: side), let nf = terrain.screenFloor(of: n) else { return false }
            return nf.width > config.bodyWidth * 2
        }
    }

    /// 同じ高さで連続している床をまとめた歩行可能範囲
    private func reachableRange(from f: Floor) -> ClosedRange<CGFloat> {
        var lo = f.minX, hi = f.maxX
        var changed = true
        while changed {
            changed = false
            for o in terrain.floors where abs(o.y - f.y) < 1 {
                if o.maxX >= lo - 1 && o.minX < lo { lo = o.minX; changed = true }
                if o.minX <= hi + 1 && o.maxX > hi { hi = o.maxX; changed = true }
            }
        }
        return lo...hi
    }

    private func setActivity(_ a: Activity, duration: Double) {
        leaveActivity(for: a)
        activity = a
        timeLeft = duration
        if ![.walk, .goToEdge, .jumpDown, .climb, .hang, .crossScreen, .jumpUp].contains(a) { targetX = nil }
    }

    private func startFalling(_ v: CGVector) {
        leaveActivity(for: .falling)
        motion = .falling(v)
        activity = .falling
        targetX = nil
    }

    private func landing(from a: CGPoint, to b: CGPoint) -> Floor? {
        terrain.floors
            .filter { $0.contains(x: b.x) && $0.y <= a.y + 0.5 && $0.y >= b.y }
            .max { $0.y < $1.y }
    }

    /// 画面の外へ飛び出さないようにする。隣の画面とつながっている辺は素通りできる。
    private func clampToScreensHorizontally() {
        guard let s = terrain.screen(columnContaining: position) else { return }
        let half = config.bodyWidth / 2
        let lo = terrain.adjacentScreen(to: s, side: .left) == nil ? s.visibleFrame.minX + half : -CGFloat.greatestFiniteMagnitude
        let hi = terrain.adjacentScreen(to: s, side: .right) == nil ? s.visibleFrame.maxX - half : CGFloat.greatestFiniteMagnitude
        position.x = min(max(position.x, lo), hi)
        if position.y > s.visibleFrame.maxY - config.bodyHeight { position.y = s.visibleFrame.maxY - config.bodyHeight }
    }

    /// 画面外に出てしまったときに最寄りの画面の床に戻す
    private func rescue() {
        guard let s = terrain.nearestScreen(to: position),
              let f = terrain.floors.first(where: { $0.owner == .screen(s.id) }) else { return }
        position = CGPoint(x: min(max(position.x, f.minX + config.bodyWidth), f.maxX - config.bodyWidth), y: f.y)
        motion = .grounded(f)
        setActivity(.idle, duration: 2)
    }

    private func updateEnergy(_ dt: Double) {
        if config.lifeEnabled {
            let kind: LifeActivityKind
            switch motion {
            case .grounded: kind = activity == .eat && meal?.phase == .approach ? .light : activity.lifeKind
            case .climbing, .hanging: kind = .active
            default: kind = .light
            }
            life.advance(dt, kind: kind)
            return
        }
        switch activity {
        case .sleep:
            baseEnergy = min(1, baseEnergy + dt / 120)
            if baseEnergy >= 1 && timeLeft > 3 { timeLeft = 3 }
        case .doze, .sit: baseEnergy = min(1, baseEnergy + dt / 900)
        default: baseEnergy = max(0, baseEnergy - dt / 2700)
        }
    }

    // MARK: - 表示用

    public var snapshot: Snapshot {
        let pose: Pose
        var emote: Emote = .none
        switch motion {
        case .falling: pose = .fall
        case .dragged: pose = .dragged; emote = .surprise
        case .climbing: pose = .climb
        case .hanging: pose = .hang
        case .grounded:
            switch activity {
            case .walk, .goToEdge, .jumpDown, .climb, .hang, .crossScreen, .jumpUp: pose = targetX == nil ? .stand : .walk
            case .sit: pose = .sit
            case .sleep: pose = .sleep; emote = .sleepy
            case .doze: pose = .stand; emote = .sleepy
            case .stretch: pose = .stretch; emote = .stretch
            case .joy: pose = .joy; emote = .joy
            case .react: pose = reactionPose; emote = reactionEmote
            case .playBall: pose = running ? .walk : .stand
            case .eat:
                switch meal?.phase {
                case .approach?: pose = walkingNow ? .walk : .stand
                case .sitDown?: pose = .sit
                case .eating?: pose = meal!.biting ? .eat : .chew; emote = meal!.biting ? .none : .munch
                case .finished?: pose = .eatFinished
                case nil: pose = .stand
                }
            case .prepareMeal: pose = .prepareMeal; emote = .joy
            case .nap: pose = .nap; emote = .sleepy
            case .wakeUp: pose = .wakeUp; emote = .yawn
            case .groom: pose = .groom; emote = .sparkle
            case .rest: pose = .rest
            case .interact: pose = interactLooking ? .interested : (walkingNow ? .walk : .stand)
            default: pose = .stand
            }
        }
        if let (e, _) = transientEmote { emote = e }
        let resolved = catalog.resolve(pose, facing: facing)
        let bob: CGFloat = resolved.bob && pose == .walk ? abs(sin(walkDistance / 14 * .pi)) * 2.5 : 0
        return Snapshot(position: position, pose: pose, facing: facing, emote: emote, activity: activity, bobOffset: bob)
    }

    /// テスト用：現在の活動を強制する
    public func force(_ a: Activity, duration: Double = 10) {
        guard case .grounded(let f) = motion else { return }
        setActivity(a, duration: duration)
        prepare(a, on: f)
    }
}

// MARK: - 生活（食事・睡眠・昼寝・物との関わり）

extension MascotSimulation {
    /// 置かれた・動かされた食べ物に気付く（App 層がユーザーの操作のあとに呼ぶ）
    public func noticeFood(_ id: Int) {
        guard config.lifeEnabled, !config.paused, case .grounded = motion,
              activity.isInterruptibleByLife || activity == .react,
              let o = world.object(id), let info = o.kind.food, o.isEdible else { return }
        life.state.curiosity = min(100, life.state.curiosity + 8)
        let dx = o.position.x - position.x
        let look: Facing = abs(dx) < config.bodyWidth ? .front : (dx > 0 ? .right : .left)
        react(pose: .interested, emote: info.isFavorite ? .heart : .surprise, duration: 1.5)
        if catalog.has(.stand, facing: look) { facing = look }
        notice(.foundFood(o.kind, favorite: info.isFavorite))
        lifeCheckTimer = 0
    }

    /// 生活の用事を今すぐ始める（テスト・デバッグ用）。始められなければ false。
    @discardableResult
    public func beginLife(_ intent: LifeIntent) -> Bool {
        guard case .grounded(let f) = motion else { return false }
        return begin(intent, on: f)
    }

    /// 今の状況で生活の判断をする（テスト用にも公開）
    public func currentLifeIntent() -> LifeIntent? {
        guard case .grounded(let f) = motion else { return nil }
        return decideLife(on: f)
    }

    // MARK: 判断

    func decideLife(on f: Floor) -> LifeIntent? {
        let ctx = LifeContext(minute: life.minute, state: life.state, schedule: life.schedule, done: life.done,
                              napsToday: life.napsToday, foods: reachableFoods(from: f),
                              stayAwake: clock < stayAwakeUntil, justAte: justAte)
        return life.planner.decide(ctx, rng: &rng)
    }

    /// 1 秒ごと：急ぎの用事（就寝・食事）があれば、今の行動を切り上げる
    func checkLifeInterrupt(on f: Floor, _ dt: Double) -> Bool {
        guard config.lifeEnabled, !config.paused else { return false }
        lifeCheckTimer -= dt
        guard lifeCheckTimer <= 0 else { return false }
        lifeCheckTimer = 1
        guard activity.isInterruptibleByLife, let intent = decideLife(on: f), intent.isUrgent else { return false }
        lastActivity = activity
        return begin(intent, on: f)
    }

    /// 用事を始める。始めなかった（食事を見送った など）ときは false。
    func begin(_ intent: LifeIntent, on f: Floor) -> Bool {
        let onWindow: Bool = { if case .window = f.owner { return true } else { return false } }()
        switch intent {
        case .sleepNight:
            setActivity(.sleep, duration: .greatestFiniteMagnitude)
            sleepingAtNight = true
            facing = .front
            notice(.goingToSleep)
        case .groom:
            life.markDone(.groom)
            setActivity(.groom, duration: Double.random(in: 8...12, using: &rng))
            facing = .front
            notice(.grooming)
        case .eat(let id, let slot):
            // 食べ物は画面の床か机の上にあるので、窓の上にいたら先に降りる
            if onWindow { return startJumpDown(on: f) }
            return beginEat(foodID: id, slot: slot, on: f)
        case .prepareMeal(let kind, let slot):
            if onWindow { return startJumpDown(on: f) }
            setActivity(.prepareMeal, duration: 3)
            pendingDish = (kind, slot)
            facing = .front
            notice(.preparing(kind))
        case .skipMeal(let slot):
            life.markDone(slot)
            notice(.skippedMeal(slot))
            return false
        case .nap:
            life.countNap()
            setActivity(.nap, duration: Double.random(in: config.napDuration, using: &rng))
            facing = .front
            notice(.napping)
        case .rest:
            justAte = false
            let d = planner.spec(.rest)?.duration ?? 20...40
            setActivity(.rest, duration: Double.random(in: d, using: &rng))
            facing = .front
        }
        return true
    }

    private func startJumpDown(on f: Floor) -> Bool {
        setActivity(.jumpDown, duration: 30)
        prepare(.jumpDown, on: f)
        return true
    }

    // MARK: 食事

    func beginEat(foodID: Int, slot: LifeEvent?, on f: Floor) -> Bool {
        guard let food = world.object(foodID), let info = food.kind.food else { return false }
        mealToken += 1
        guard world.reserve(foodID, token: mealToken) else { return false }
        var seat = world.seat(for: food, from: position.x, bodyWidth: config.bodyWidth)
        let range = reachableRange(from: f)
        let margin = config.bodyWidth / 2
        seat.x = min(max(seat.x, range.lowerBound + margin), max(range.lowerBound + margin, range.upperBound - margin))
        setActivity(.eat, duration: 120)   // 歩いて行くのにかかる時間の上限
        meal = MealSession(foodID: foodID, token: mealToken, slot: slot, seat: seat)
        if info.isFavorite { showEmote(.heart, for: 1.5) }
        notice(.startedEating(food.kind))
        return true
    }

    func stepEat(on f: Floor, _ dt: Double) {
        guard var m = meal else { finishActivity(); return }
        // 食べ物を動かされた・消された（予約が外れた）ら中断
        guard world.isReserved(m.foodID, by: m.token), let food = world.object(m.foodID), let info = food.kind.food else {
            abortMeal(emote: .question)
            return
        }
        switch m.phase {
        case .approach:
            let arrived = walkStep(toward: m.seat.x, on: f, dt, speed: 1.2)
            if arrived {
                // 行き止まりで届かなかった
                guard abs(m.seat.x - position.x) <= config.bodyWidth, abs(m.seat.floorY - position.y) < 2 else {
                    abortMeal(emote: .question); return
                }
                m.phase = .sitDown
                m.phaseLeft = 0.8
                facing = .front
            } else if timeLeft <= 0 {
                abortMeal(emote: .dots); return
            }
        case .sitDown:
            m.phaseLeft -= dt
            if m.phaseLeft <= 0 {
                m.phase = .eating
                m.eatLeft = info.eatDuration
                m.biting = true
                m.phaseLeft = 1.0
            }
        case .eating:
            m.eatLeft -= dt
            m.phaseLeft -= dt
            if m.phaseLeft <= 0 { m.biting.toggle(); m.phaseLeft = m.biting ? 1.0 : 1.4 }
            if m.eatLeft <= 0 {
                guard let eaten = world.consumeServing(m.foodID, token: m.token) else { abortMeal(emote: .question); return }
                life.state.eat(eaten, rates: life.rates)
                if let slot = m.slot { life.markDone(slot) }
                justAte = true
                m.phase = .finished
                m.phaseLeft = 2.5
                showEmote(eaten.isFavorite ? .heart : .yummy, for: 2.5)
                notice(.ate(food.kind, favorite: eaten.isFavorite))
            }
        case .finished:
            m.phaseLeft -= dt
            if m.phaseLeft <= 0 {
                meal = nil
                finishActivity()
                return
            }
        }
        meal = m
    }

    private func abortMeal(emote: Emote) {
        if let m = meal { world.release(token: m.token) }
        meal = nil
        setActivity(.idle, duration: 2)
        showEmote(emote, for: 1.5)
    }

    /// 用意した料理を置いて、食べ始める
    func serveDish(on f: Floor) {
        guard let dish = pendingDish else { finishActivity(); return }
        pendingDish = nil
        let p = world.placeForNewFood(near: position, facing: facing, bodyWidth: config.bodyWidth, reachable: reachableRange(from: f))
        let id = world.add(dish.kind, at: p, terrain: terrain, preparedBySuzu: true)
        if !beginEat(foodID: id, slot: dish.slot, on: f) { finishActivity() }
    }

    /// 歩いて行ける食べ物（予約されていないもの）
    func reachableFoods(from f: Floor) -> [(id: Int, info: FoodInfo, distance: CGFloat)] {
        let range = reachableRange(from: f)
        return world.edibleFoods.compactMap { o in
            guard !world.isReserved(o.id), let info = o.kind.food else { return nil }
            let seat = world.seat(for: o, from: position.x, bodyWidth: config.bodyWidth)
            // 窓の上にいるときは、降りれば届く画面の床の物も候補にする
            let onWindow: Bool = { if case .window = f.owner { return true } else { return false } }()
            if !onWindow {
                guard abs(seat.floorY - f.y) < 2, seat.x >= range.lowerBound - 1, seat.x <= range.upperBound + 1 else { return nil }
            } else if terrain.screen(columnContaining: CGPoint(x: seat.x, y: seat.floorY)) != terrain.screen(columnContaining: position) {
                return nil
            }
            return (o.id, info, abs(seat.x - position.x))
        }
    }

    // MARK: 物を見に行く

    func interactCandidates(from f: Floor) -> [WorldObject] {
        let range = reachableRange(from: f)
        return world.objects.filter { o in
            !o.consumed && !world.isReserved(o.id) && range.contains(o.position.x)
                && abs((world.desk(under: o)?.position.y ?? o.position.y) - f.y) < 2
        }
    }

    func stepInteract(on f: Floor, _ dt: Double) {
        if interactLooking {
            if timeLeft <= 0 { finishActivity() }
            return
        }
        guard let tx = targetX, let id = interactTarget, let o = world.object(id) else { finishActivity(); return }
        if walkStep(toward: tx, on: f, dt) {
            interactLooking = true
            targetX = nil
            timeLeft = Double.random(in: 3...5, using: &rng)
            let dx = o.position.x - position.x
            facing = abs(dx) < config.bodyWidth * 0.3 ? .front : (dx > 0 ? .right : .left)
            if !catalog.has(.stand, facing: facing) && !catalog.has(.interested, facing: facing) { facing = .front }
            life.state.curiosity = max(0, life.state.curiosity - 15)
            showEmote(o.kind.food?.isFavorite == true ? .heart : .question, for: 2)
        } else if timeLeft <= 0 {
            finishActivity()
        }
    }

    // MARK: 共通

    /// tx へ向かって 1 コマ歩く。着いた（またはそれ以上進めない）ら true。
    func walkStep(toward tx: CGFloat, on floor: Floor, _ dt: Double, speed: CGFloat = 1) -> Bool {
        if abs(tx - position.x) < 0.5 { position.x = tx; return true }
        let dir: CGFloat = tx > position.x ? 1 : -1
        facing = dir > 0 ? .right : .left
        let stepLen = min(config.walkSpeed * speed * CGFloat(dt), abs(tx - position.x))
        let nx = position.x + dir * stepLen
        walkDistance += stepLen
        if !floor.contains(x: nx) {
            if let next = terrain.floor(at: nx, y: floor.y) { motion = .grounded(next) }
            else { position.x = min(max(nx, floor.minX), floor.maxX); return true }
        }
        position.x = nx
        walkingNow = true
        return abs(tx - position.x) < 0.5
    }

    /// 行動が変わるときの後片付け（食事の予約を外す など）
    func leaveActivity(for next: Activity) {
        if next != .eat, let m = meal {
            world.release(token: m.token)
            meal = nil
        }
        if next != .sleep { sleepingAtNight = false }
        if next != .prepareMeal { pendingDish = nil }
        if next != .interact { interactTarget = nil; interactLooking = false }
    }
}
