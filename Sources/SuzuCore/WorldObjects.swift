import CoreGraphics
import Foundation

/// デスクトップに置ける物（家具・食べ物・飲み物）
public enum ObjectKind: String, Codable, CaseIterable, Sendable {
    case desk, chair, sushi, meat, rice, cake, drink

    public var isFood: Bool { food != nil }
    public var isFurniture: Bool { self == .desk || self == .chair }
    public var food: FoodInfo? { FoodInfo.catalog[self] }
    public static let foods: [ObjectKind] = [.sushi, .meat, .rice, .cake, .drink]

    /// 画像の名前（manifest の objects に登録すると、その画像で描く。なければ仮の絵）
    public var imageName: String { "obj_\(rawValue)" }

    /// 大きさ（鈴の身長に対する比）
    public func size(bodyHeight h: CGFloat) -> CGSize {
        switch self {
        case .desk: CGSize(width: h * 0.95, height: h * 0.42)
        case .chair: CGSize(width: h * 0.4, height: h * 0.5)
        case .drink: CGSize(width: h * 0.13, height: h * 0.2)
        case .cake: CGSize(width: h * 0.22, height: h * 0.17)
        default: CGSize(width: h * 0.28, height: h * 0.15)
        }
    }
}

/// 食べ物の個性（数値とルールで判断する）
public struct FoodInfo: Equatable, Sendable {
    public var kind: ObjectKind
    public var nameJa: String
    public var nameEn: String
    /// 空腹の回復量（0〜100）
    public var hungerRecovery: Double
    /// 1 人前を食べるのにかかる時間（現実の秒）
    public var eatDuration: Double
    /// 好き度（0〜100。90 以上は大好物）
    public var liking: Double
    /// 何回食べられるか（1 回の食事で 1 人前）
    public var servings: Int
    /// おやつ・飲み物（おやつの時間に選ばれやすい）
    public var isSnack: Bool

    public var isFavorite: Bool { liking >= 90 }

    public static let catalog: [ObjectKind: FoodInfo] = [
        .sushi: FoodInfo(kind: .sushi, nameJa: "お寿司", nameEn: "Sushi", hungerRecovery: 45, eatDuration: 28, liking: 95, servings: 1, isSnack: false),
        .meat:  FoodInfo(kind: .meat,  nameJa: "お肉",   nameEn: "Steak", hungerRecovery: 50, eatDuration: 32, liking: 85, servings: 1, isSnack: false),
        .rice:  FoodInfo(kind: .rice,  nameJa: "ご飯",   nameEn: "Rice",  hungerRecovery: 35, eatDuration: 24, liking: 70, servings: 2, isSnack: false),
        .cake:  FoodInfo(kind: .cake,  nameJa: "ケーキ", nameEn: "Cake",  hungerRecovery: 20, eatDuration: 18, liking: 100, servings: 1, isSnack: true),
        .drink: FoodInfo(kind: .drink, nameJa: "飲み物", nameEn: "Drink", hungerRecovery: 8,  eatDuration: 10, liking: 75, servings: 3, isSnack: true),
    ]
}

/// 置かれている物 1 つ。position は「底辺の中央」をグローバル座標（鈴と同じ・y 上向き）で表す。
public struct WorldObject: Codable, Equatable, Identifiable, Sendable {
    public var id: Int
    public var kind: ObjectKind
    public var position: CGPoint
    /// 残りの人前（食べ物のみ）
    public var servingsLeft: Int
    /// 食べ終わって空になった
    public var consumed: Bool
    /// 鈴が自分で用意した（食べ終わったら片付ける）
    public var preparedBySuzu: Bool

    public init(id: Int, kind: ObjectKind, position: CGPoint, preparedBySuzu: Bool = false) {
        self.id = id; self.kind = kind; self.position = position
        self.servingsLeft = kind.food?.servings ?? 0
        self.consumed = false
        self.preparedBySuzu = preparedBySuzu
    }

    enum CodingKeys: String, CodingKey { case id, kind, x, y, servingsLeft, consumed, preparedBySuzu }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(Int.self, forKey: .id)
        kind = try c.decode(ObjectKind.self, forKey: .kind)
        position = CGPoint(x: try c.decode(Double.self, forKey: .x), y: try c.decode(Double.self, forKey: .y))
        servingsLeft = try c.decodeIfPresent(Int.self, forKey: .servingsLeft) ?? (kind.food?.servings ?? 0)
        consumed = try c.decodeIfPresent(Bool.self, forKey: .consumed) ?? false
        preparedBySuzu = try c.decodeIfPresent(Bool.self, forKey: .preparedBySuzu) ?? false
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id); try c.encode(kind, forKey: .kind)
        try c.encode(Double(position.x), forKey: .x); try c.encode(Double(position.y), forKey: .y)
        try c.encode(servingsLeft, forKey: .servingsLeft); try c.encode(consumed, forKey: .consumed)
        try c.encode(preparedBySuzu, forKey: .preparedBySuzu)
    }

    /// まだ食べられる食べ物か
    public var isEdible: Bool { kind.isFood && !consumed && servingsLeft > 0 }
}

/// 食事のときに鈴が行く場所
public struct Seat: Equatable, Sendable {
    /// 鈴の足の位置（x）と床の高さ
    public var x: CGFloat
    public var floorY: CGFloat
    /// 机で食べるか（机の後ろに座る）
    public var atDesk: Bool
    /// 食べ物のある向き
    public var facing: Facing
}

/// 家具・食べ物の管理（WorldObjectManager）。配置・移動・削除・座る位置・食べ物の予約と消費を受け持つ。
/// 表示は App 層が `objects` と `revision` を見て行う。Windows 版 `WorldObjects.cs` と同じ内容。
public final class WorldObjects {
    public private(set) var objects: [WorldObject] = []
    /// 変更のたびに増える（App 層が表示を作り直す合図）
    public private(set) var revision = 0
    /// 物の大きさの基準（鈴の身長）
    public var bodyHeight: CGFloat = 180 {
        didSet { if bodyHeight != oldValue { restackFoods() } }
    }
    private var nextID = 1
    /// 食べ物 ID → 予約した食事の番号（同じ食べ物を 2 回食べないように）
    private var reservations: [Int: Int] = [:]
    /// 空になった時刻（少ししたら片付ける）
    private var emptiedAt: [Int: Double] = [:]
    private var clock: Double = 0
    /// 空になった食べ物を片付けるまでの秒数
    public var clearEmptyAfter: Double = 4

    public init() {}

    public func object(_ id: Int) -> WorldObject? { objects.first { $0.id == id } }
    public var desks: [WorldObject] { objects.filter { $0.kind == .desk } }
    public var chairs: [WorldObject] { objects.filter { $0.kind == .chair } }
    public var edibleFoods: [WorldObject] { objects.filter(\.isEdible) }

    // MARK: - 置く・動かす・消す

    /// 置く（足場に合わせて位置を整える）。食べ物は机の上に落とすと机の上に載る。
    @discardableResult
    public func add(_ kind: ObjectKind, at p: CGPoint, terrain: Terrain, preparedBySuzu: Bool = false) -> Int {
        let id = nextID
        nextID += 1
        var o = WorldObject(id: id, kind: kind, position: p, preparedBySuzu: preparedBySuzu)
        o.position = snapped(o, at: p, terrain: terrain)
        objects.append(o)
        changed()
        return id
    }

    /// ドラッグ中の移動（足場には合わせない）。食事の予約は取り消す。机を動かすと上の食べ物も一緒に動く。
    public func move(_ id: Int, to p: CGPoint) {
        guard let i = index(id) else { return }
        let old = objects[i].position
        reservations[id] = nil
        objects[i].position = p
        if objects[i].kind == .desk { shiftFoods(onDeskAt: old, by: CGVector(dx: p.x - old.x, dy: p.y - old.y), excluding: id) }
        changed()
    }

    /// ドラッグを終えて置いた（足場に合わせる）
    public func drop(_ id: Int, at p: CGPoint, terrain: Terrain) {
        guard let i = index(id) else { return }
        reservations[id] = nil
        let old = objects[i].position
        let snappedPos = snapped(objects[i], at: p, terrain: terrain)
        objects[i].position = snappedPos
        if objects[i].kind == .desk {
            shiftFoods(onDeskAt: old, by: CGVector(dx: snappedPos.x - old.x, dy: snappedPos.y - old.y), excluding: id)
        }
        changed()
    }

    public func remove(_ id: Int) {
        guard let i = index(id) else { return }
        objects.remove(at: i)
        reservations[id] = nil
        emptiedAt[id] = nil
        changed()
    }

    public func removeAll() {
        objects.removeAll()
        reservations.removeAll()
        emptiedAt.removeAll()
        changed()
    }

    /// 画面の構成が変わったとき：床からずれた物を置き直す
    public func resnap(terrain: Terrain) {
        var moved = false
        for i in objects.indices where !objects[i].kind.isFood {
            let p = snapped(objects[i], at: objects[i].position, terrain: terrain)
            if p != objects[i].position { objects[i].position = p; moved = true }
        }
        for i in objects.indices where objects[i].kind.isFood {
            let p = snapped(objects[i], at: objects[i].position, terrain: terrain)
            if p != objects[i].position { objects[i].position = p; moved = true }
        }
        if moved { changed() }
    }

    /// 毎フレーム：空になった食べ物を少ししたら片付ける
    public func step(_ dt: Double) {
        clock += dt
        let expired = emptiedAt.filter { clock - $0.value >= clearEmptyAfter }.map(\.key)
        guard !expired.isEmpty else { return }
        for id in expired { emptiedAt[id] = nil }
        objects.removeAll { expired.contains($0.id) }
        changed()
    }

    // MARK: - 机・座る位置

    /// 机の天板の高さ
    public func deskTop(_ desk: WorldObject) -> CGFloat { desk.position.y + ObjectKind.desk.size(bodyHeight: bodyHeight).height }

    public func deskSpan(_ desk: WorldObject) -> ClosedRange<CGFloat> {
        let w = ObjectKind.desk.size(bodyHeight: bodyHeight).width
        return (desk.position.x - w / 2)...(desk.position.x + w / 2)
    }

    /// 食べ物が載っている机
    public func desk(under food: WorldObject) -> WorldObject? {
        desks.first { foodOn(desk: $0.id, food: food, deskAt: $0.position) }
    }

    private func foodOn(desk id: Int, food: WorldObject, deskAt p: CGPoint) -> Bool {
        guard food.kind.isFood else { return false }
        let s = ObjectKind.desk.size(bodyHeight: bodyHeight)
        return abs(food.position.y - (p.y + s.height)) < 2 && abs(food.position.x - p.x) <= s.width / 2 + 1
    }

    /// 机の近くの椅子（机の幅の中にある椅子）
    public func chair(near desk: WorldObject) -> WorldObject? {
        let span = deskSpan(desk)
        return chairs.filter { abs($0.position.y - desk.position.y) < 2 && span.contains($0.position.x) }
            .min { abs($0.position.x - desk.position.x) < abs($1.position.x - desk.position.x) }
    }

    /// その食べ物を食べるときに鈴が行く場所。机の上なら机の後ろ（椅子があれば椅子）、床なら食べ物の隣。
    public func seat(for food: WorldObject, from x: CGFloat, bodyWidth: CGFloat) -> Seat {
        if let d = desk(under: food) {
            let sx = chair(near: d)?.position.x ?? food.position.x
            return Seat(x: sx, floorY: d.position.y, atDesk: true, facing: .front)
        }
        let w = food.kind.size(bodyHeight: bodyHeight).width
        let side: CGFloat = x <= food.position.x ? -1 : 1
        return Seat(x: food.position.x + side * (bodyWidth * 0.45 + w * 0.5), floorY: food.position.y, atDesk: false,
                    facing: side < 0 ? .right : .left)
    }

    /// 鈴が自分で食べ物を出すときの置き場所：近くの机の上（なければ足元の横）
    public func placeForNewFood(near p: CGPoint, facing: Facing, bodyWidth: CGFloat, reachable: ClosedRange<CGFloat>) -> CGPoint {
        let reachableDesks = desks.filter { abs($0.position.y - p.y) < 2 && reachable.contains($0.position.x) }
        if let d = reachableDesks.min(by: { abs($0.position.x - p.x) < abs($1.position.x - p.x) }) {
            // 先に載っている物と重ならないよう、少しずらす
            let n = edibleFoods.filter { desk(under: $0)?.id == d.id }.count
            let span = deskSpan(d)
            let x = min(max(d.position.x + CGFloat((n % 3) - 1) * bodyHeight * 0.25,
                            span.lowerBound + bodyHeight * 0.15), span.upperBound - bodyHeight * 0.15)
            return CGPoint(x: x, y: deskTop(d))
        }
        let dir: CGFloat = facing == .left ? -1 : 1
        var x = p.x + dir * bodyWidth * 0.9
        if !reachable.contains(x) { x = p.x - dir * bodyWidth * 0.9 }
        return CGPoint(x: min(max(x, reachable.lowerBound + bodyWidth * 0.3), reachable.upperBound - bodyWidth * 0.3), y: p.y)
    }

    // MARK: - 食事の予約と消費（二重消費を防ぐ）

    /// 食べる前に予約する。ほかの食事が予約中・食べられない物なら false。
    public func reserve(_ id: Int, token: Int) -> Bool {
        guard let o = object(id), o.isEdible else { return false }
        if let t = reservations[id], t != token { return false }
        reservations[id] = token
        return true
    }

    public func isReserved(_ id: Int, by token: Int) -> Bool { reservations[id] == token }
    public func isReserved(_ id: Int) -> Bool { reservations[id] != nil }

    /// 予約を取り消す（食事の中断）
    public func release(token: Int) {
        reservations = reservations.filter { $0.value != token }
    }

    /// 1 人前を食べ終えた。予約した本人だけが 1 回だけ消費できる（予約はここで消える）。
    public func consumeServing(_ id: Int, token: Int) -> FoodInfo? {
        guard reservations[id] == token, let i = index(id), objects[i].isEdible, let info = objects[i].kind.food else {
            return nil
        }
        reservations[id] = nil
        objects[i].servingsLeft -= 1
        if objects[i].servingsLeft <= 0 {
            objects[i].servingsLeft = 0
            objects[i].consumed = true
            emptiedAt[id] = clock
        }
        changed()
        return info
    }

    // MARK: - 保存と復元

    public struct Saved: Codable, Equatable, Sendable {
        public var objects: [WorldObject]
        public var nextID: Int
    }

    public var saved: Saved { Saved(objects: objects, nextID: nextID) }

    /// 復元。空になっていた物は片付け、予約は持ち越さない。
    public func restore(_ s: Saved) {
        objects = s.objects.filter { !($0.kind.isFood && ($0.consumed || $0.servingsLeft <= 0)) }
        nextID = max(s.nextID, (objects.map(\.id).max() ?? 0) + 1)
        reservations.removeAll()
        emptiedAt.removeAll()
        changed()
    }

    // MARK: - 内部

    private func index(_ id: Int) -> Int? { objects.firstIndex { $0.id == id } }
    private func changed() { revision += 1 }

    /// 画面の床（ウィンドウの上は動くので使わない）のうち、p の真下にある一番高いもの
    private func screenFloor(below p: CGPoint, terrain: Terrain) -> Floor? {
        let floors = terrain.floors.filter { if case .screen = $0.owner { return true } else { return false } }
        if let f = floors.filter({ $0.contains(x: p.x) && $0.y <= p.y + 2 }).max(by: { $0.y < $1.y }) { return f }
        // 画面の外に落とされたときは、いちばん近い床へ
        return floors.min { dist($0, p) < dist($1, p) }
    }

    private func dist(_ f: Floor, _ p: CGPoint) -> CGFloat {
        let dx = p.x < f.minX ? f.minX - p.x : (p.x > f.maxX ? p.x - f.maxX : 0)
        return dx + abs(p.y - f.y) * 0.5
    }

    private func snapped(_ o: WorldObject, at p: CGPoint, terrain: Terrain) -> CGPoint {
        let size = o.kind.size(bodyHeight: bodyHeight)
        if o.kind.isFood {
            // 机の上（天板より少し下に落としても載せる）
            if let d = desks.filter({ $0.id != o.id && deskSpan($0).contains(p.x) && p.y >= $0.position.y + 4 })
                .max(by: { deskTop($0) < deskTop($1) }) {
                let span = deskSpan(d)
                let x = min(max(p.x, span.lowerBound + size.width / 2), span.upperBound - size.width / 2)
                return CGPoint(x: x, y: deskTop(d))
            }
        }
        guard let f = screenFloor(below: p, terrain: terrain) else { return p }
        let half = size.width / 2
        let x = f.width > size.width ? min(max(p.x, f.minX + half), f.maxX - half) : (f.minX + f.maxX) / 2
        return CGPoint(x: x, y: f.y)
    }

    /// 位置 deskPos にあった机の上の食べ物を、机と一緒にずらす（予約は取り消す）
    private func shiftFoods(onDeskAt deskPos: CGPoint, by d: CGVector, excluding deskID: Int) {
        let newTop = (deskPos.y + d.dy) + ObjectKind.desk.size(bodyHeight: bodyHeight).height
        for i in objects.indices where foodOn(desk: deskID, food: objects[i], deskAt: deskPos) {
            objects[i].position.x += d.dx
            objects[i].position.y = newTop
            reservations[objects[i].id] = nil
        }
    }

    /// 大きさが変わったとき：机の上の食べ物を新しい天板の高さに載せ直す
    private func restackFoods() {
        for d in desks {
            let span = deskSpan(d), top = deskTop(d)
            for i in objects.indices where objects[i].kind.isFood && span.contains(objects[i].position.x)
                && objects[i].position.y > d.position.y + 1 && objects[i].position.y < d.position.y + bodyHeight {
                objects[i].position.y = top
            }
        }
        revision += 1
    }
}
