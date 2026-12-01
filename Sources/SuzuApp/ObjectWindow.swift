import AppKit
import SuzuCore

protocol ObjectViewDelegate: AnyObject {
    /// ドラッグで動かしている（物の底辺の中央・グローバル座標）
    func objectMoved(_ id: Int, to bottomCenter: CGPoint)
    /// 離した
    func objectDropped(_ id: Int, at bottomCenter: CGPoint)
    /// 右クリックのメニュー
    func objectMenu(_ id: Int) -> NSMenu
}

/// 家具・食べ物を 1 つずつ表示する透過パネル群。Windows 版の `ObjectWindow.cs` に相当。
/// 画像が manifest に登録されていればそれを、なければ仮の絵（プログラムで描いた図形）を描く。
final class ObjectLayer {
    private var panels: [Int: ObjectPanel] = [:]
    private var drawnRevision = -1
    weak var delegate: ObjectViewDelegate?
    /// 画像（manifest の objects に登録されたもの）
    var imageFor: (ObjectKind) -> CGImage? = { _ in nil }

    /// 世界の物に合わせてパネルを作り直し、位置を合わせる。重なり順は 椅子 < 鈴 < 机 < 食べ物。
    func sync(_ world: WorldObjects, bodyHeight: CGFloat, level: NSWindow.Level, alpha: CGFloat, mascot: NSWindow, visible: Bool) {
        guard visible else { hideAll(); return }
        guard world.revision != drawnRevision || panels.count != world.objects.count else { return }
        drawnRevision = world.revision
        let ids = Set(world.objects.map(\.id))
        for (id, p) in panels where !ids.contains(id) { p.panel.orderOut(nil); panels[id] = nil }
        var created = false
        for o in world.objects {
            let p: ObjectPanel
            if let existing = panels[o.id] { p = existing } else {
                p = ObjectPanel(id: o.id)
                p.view.delegate = delegate
                panels[o.id] = p
                created = true
            }
            p.panel.level = level
            p.panel.alphaValue = alpha
            p.update(o, size: o.kind.size(bodyHeight: bodyHeight), image: imageFor(o.kind))
            if !p.panel.isVisible { p.panel.orderFrontRegardless(); created = true }
        }
        if created { restack(world, mascot: mascot) }
    }

    /// 重なり順を整える
    func restack(_ world: WorldObjects, mascot: NSWindow) {
        guard mascot.isVisible else { return }
        let order: [ObjectKind] = [.chair, .desk, .sushi, .meat, .rice, .cake, .drink]
        var above = mascot.windowNumber
        for k in order {
            for o in world.objects where o.kind == k {
                guard let p = panels[o.id] else { continue }
                if k == .chair { p.panel.order(.below, relativeTo: mascot.windowNumber) }
                else { p.panel.order(.above, relativeTo: above); above = p.panel.windowNumber }
            }
        }
    }

    func hideAll() {
        for p in panels.values { p.panel.orderOut(nil) }
        panels.removeAll()
        drawnRevision = -1
    }

    func setAppearance(level: NSWindow.Level, alpha: CGFloat) {
        for p in panels.values { p.panel.level = level; p.panel.alphaValue = alpha }
    }

    /// 表示を作り直す（大きさが変わったときなど）
    func invalidate() { drawnRevision = -1 }
}

final class ObjectPanel {
    let panel: MascotPanel
    let view: ObjectView

    init(id: Int) {
        panel = MascotPanel(size: NSSize(width: 40, height: 40))
        view = ObjectView(frame: NSRect(x: 0, y: 0, width: 40, height: 40))
        view.objectID = id
        panel.contentView = view
    }

    func update(_ o: WorldObject, size: CGSize, image: CGImage?) {
        let w = ceil(size.width) + 4, h = ceil(size.height) + 4
        if panel.frame.size != NSSize(width: w, height: h) {
            panel.setContentSize(NSSize(width: w, height: h))
            view.frame = NSRect(x: 0, y: 0, width: w, height: h)
        }
        view.configure(kind: o.kind, empty: o.consumed, servings: o.servingsLeft, image: image)
        let scale = panel.backingScaleFactor
        var origin = CGPoint(x: o.position.x - w / 2, y: o.position.y - 2)
        origin.x = (origin.x * scale).rounded() / scale
        origin.y = (origin.y * scale).rounded() / scale
        if !view.isDragging && panel.frame.origin != origin { panel.setFrameOrigin(origin) }
    }
}

final class ObjectView: NSView {
    weak var delegate: ObjectViewDelegate?
    var objectID = 0
    private(set) var isDragging = false
    private var kind: ObjectKind = .desk
    private var empty = false
    private var servings = 1
    private var image: CGImage?
    private var downAt: NSPoint?
    private var grabOffset = CGVector.zero

    override var isFlipped: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func configure(kind: ObjectKind, empty: Bool, servings: Int, image: CGImage?) {
        guard kind != self.kind || empty != self.empty || servings != self.servings || image !== self.image else { return }
        self.kind = kind; self.empty = empty; self.servings = servings; self.image = image
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let g = NSGraphicsContext.current?.cgContext else { return }
        let r = bounds.insetBy(dx: 2, dy: 2)
        if let image, !empty {
            // 画像は縦横比を保って、底辺の中央に合わせる
            let s = min(r.width / CGFloat(image.width), r.height / CGFloat(image.height))
            let w = CGFloat(image.width) * s, h = CGFloat(image.height) * s
            g.interpolationQuality = .high
            g.draw(image, in: CGRect(x: r.midX - w / 2, y: r.minY, width: w, height: h))
            return
        }
        PlaceholderArt.draw(kind, in: r, empty: empty, servings: servings, g: g)
    }

    /// 透明な部分はクリックを通す（絵の外枠の四角の中だけ受ける）
    override func hitTest(_ point: NSPoint) -> NSView? {
        let p = convert(point, from: superview)
        return bounds.insetBy(dx: 2, dy: 2).contains(p) ? self : nil
    }

    override func mouseDown(with event: NSEvent) {
        let p = NSEvent.mouseLocation
        downAt = p
        isDragging = false
        if let w = window { grabOffset = CGVector(dx: w.frame.midX - p.x, dy: w.frame.minY + 2 - p.y) }
    }

    override func mouseDragged(with event: NSEvent) {
        guard let start = downAt else { return }
        let p = NSEvent.mouseLocation
        if !isDragging && hypot(p.x - start.x, p.y - start.y) > 3 { isDragging = true }
        guard isDragging, let w = window else { return }
        let bottom = CGPoint(x: p.x + grabOffset.dx, y: p.y + grabOffset.dy)
        w.setFrameOrigin(CGPoint(x: bottom.x - w.frame.width / 2, y: bottom.y - 2))
        delegate?.objectMoved(objectID, to: bottom)
    }

    override func mouseUp(with event: NSEvent) {
        defer { downAt = nil; isDragging = false }
        guard isDragging else { return }
        let p = NSEvent.mouseLocation
        delegate?.objectDropped(objectID, at: CGPoint(x: p.x + grabOffset.dx, y: p.y + grabOffset.dy))
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let menu = delegate?.objectMenu(objectID) else { return }
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }
}

/// 画像素材がないときの仮の絵。鈴の配色（白・水色・紺）に合わせた、シンプルな 2D の図形。
enum PlaceholderArt {
    static let navy = CGColor(srgbRed: 61 / 255, green: 74 / 255, blue: 143 / 255, alpha: 1)
    static let accent = CGColor(srgbRed: 124 / 255, green: 148 / 255, blue: 217 / 255, alpha: 1)
    static let pale = CGColor(srgbRed: 219 / 255, green: 230 / 255, blue: 255 / 255, alpha: 1)
    static let white = CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1)
    static let wood = CGColor(srgbRed: 232 / 255, green: 210 / 255, blue: 176 / 255, alpha: 1)
    static let woodDark = CGColor(srgbRed: 176 / 255, green: 140 / 255, blue: 100 / 255, alpha: 1)

    static func c(_ r: Int, _ g: Int, _ b: Int) -> CGColor {
        CGColor(srgbRed: CGFloat(r) / 255, green: CGFloat(g) / 255, blue: CGFloat(b) / 255, alpha: 1)
    }

    static func draw(_ kind: ObjectKind, in r: CGRect, empty: Bool, servings: Int, g: CGContext) {
        let lw = max(1, r.height / 40)
        g.setLineWidth(lw)
        g.setStrokeColor(navy)
        switch kind {
        case .desk:
            let top = CGRect(x: r.minX, y: r.maxY - r.height * 0.16, width: r.width, height: r.height * 0.16)
            fillStroke(g, CGPath(roundedRect: top, cornerWidth: lw * 2, cornerHeight: lw * 2, transform: nil), wood)
            let apron = CGRect(x: r.minX + r.width * 0.05, y: top.minY - r.height * 0.12, width: r.width * 0.9, height: r.height * 0.12)
            fillStroke(g, CGPath(rect: apron, transform: nil), woodDark)
            let legW = r.width * 0.06
            for x in [r.minX + r.width * 0.08, r.maxX - r.width * 0.08 - legW] {
                fillStroke(g, CGPath(rect: CGRect(x: x, y: r.minY, width: legW, height: apron.minY - r.minY), transform: nil), woodDark)
            }
        case .chair:
            let seatY = r.minY + r.height * 0.45
            let back = CGRect(x: r.minX + r.width * 0.12, y: seatY, width: r.width * 0.76, height: r.maxY - seatY)
            fillStroke(g, CGPath(roundedRect: back, cornerWidth: r.width * 0.12, cornerHeight: r.width * 0.12, transform: nil), wood)
            let cushion = back.insetBy(dx: back.width * 0.16, dy: back.height * 0.2)
            fillStroke(g, CGPath(roundedRect: cushion, cornerWidth: cushion.width * 0.2, cornerHeight: cushion.width * 0.2, transform: nil), pale)
            let seat = CGRect(x: r.minX, y: seatY - r.height * 0.1, width: r.width, height: r.height * 0.12)
            fillStroke(g, CGPath(roundedRect: seat, cornerWidth: lw * 2, cornerHeight: lw * 2, transform: nil), accent)
            let legW = r.width * 0.09
            for x in [r.minX + r.width * 0.1, r.maxX - r.width * 0.1 - legW] {
                fillStroke(g, CGPath(rect: CGRect(x: x, y: r.minY, width: legW, height: seat.minY - r.minY), transform: nil), woodDark)
            }
        case .drink:
            let glass = CGRect(x: r.minX + r.width * 0.12, y: r.minY, width: r.width * 0.76, height: r.height * 0.82)
            if !empty {
                let level = 0.25 + 0.65 * CGFloat(servings) / 3
                g.setFillColor(c(170, 214, 255))
                g.fill(CGRect(x: glass.minX + lw, y: glass.minY + lw, width: glass.width - lw * 2, height: (glass.height - lw * 2) * level))
                g.setStrokeColor(c(255, 140, 170)); g.setLineWidth(lw * 1.5)
                g.move(to: CGPoint(x: glass.midX + glass.width * 0.1, y: glass.minY + glass.height * 0.3))
                g.addLine(to: CGPoint(x: glass.maxX + r.width * 0.02, y: r.maxY)); g.strokePath()
                g.setLineWidth(lw); g.setStrokeColor(navy)
            }
            g.setFillColor(white.copy(alpha: 0.25)!)
            g.addRect(glass); g.drawPath(using: .fillStroke)
        default:
            // お皿（ご飯は茶碗）
            let plate = kind == .rice
                ? CGRect(x: r.minX + r.width * 0.15, y: r.minY, width: r.width * 0.7, height: r.height * 0.55)
                : CGRect(x: r.minX, y: r.minY, width: r.width, height: r.height * 0.28)
            if kind == .rice {
                let bowl = CGMutablePath()
                bowl.move(to: CGPoint(x: plate.minX, y: plate.maxY))
                bowl.addQuadCurve(to: CGPoint(x: plate.maxX, y: plate.maxY), control: CGPoint(x: plate.midX, y: plate.minY - plate.height * 0.6))
                bowl.closeSubpath()
                fillStroke(g, bowl, pale)
            } else {
                fillStroke(g, CGPath(ellipseIn: plate, transform: nil), white)
            }
            guard !empty else { return }
            switch kind {
            case .sushi:
                for i in 0..<2 {
                    let w = r.width * 0.36, x = r.minX + r.width * (0.1 + 0.44 * CGFloat(i))
                    let rice = CGRect(x: x, y: plate.midY, width: w, height: r.height * 0.32)
                    fillStroke(g, CGPath(roundedRect: rice, cornerWidth: rice.height * 0.45, cornerHeight: rice.height * 0.45, transform: nil), white)
                    let fish = CGRect(x: x - w * 0.05, y: rice.maxY - rice.height * 0.45, width: w * 1.1, height: rice.height * 0.7)
                    fillStroke(g, CGPath(roundedRect: fish, cornerWidth: fish.height * 0.45, cornerHeight: fish.height * 0.45, transform: nil),
                               i == 0 ? c(255, 140, 100) : c(230, 70, 80))
                }
            case .meat:
                let steak = CGRect(x: r.minX + r.width * 0.12, y: plate.midY, width: r.width * 0.62, height: r.height * 0.5)
                fillStroke(g, CGPath(ellipseIn: steak, transform: nil), c(150, 85, 55))
                g.setStrokeColor(c(95, 50, 30))
                for i in 0..<3 {
                    let x = steak.minX + steak.width * (0.3 + 0.2 * CGFloat(i))
                    g.move(to: CGPoint(x: x - steak.width * 0.08, y: steak.minY + steak.height * 0.25))
                    g.addLine(to: CGPoint(x: x + steak.width * 0.08, y: steak.maxY - steak.height * 0.25))
                }
                g.strokePath(); g.setStrokeColor(navy)
                fillStroke(g, CGPath(ellipseIn: CGRect(x: steak.maxX - r.width * 0.02, y: plate.midY, width: r.width * 0.2, height: r.height * 0.3), transform: nil), c(120, 190, 110))
            case .rice:
                let dome = CGRect(x: plate.minX + plate.width * 0.04, y: plate.maxY - plate.height * 0.35, width: plate.width * 0.92,
                                  height: plate.height * (servings >= 2 ? 0.95 : 0.6))
                fillStroke(g, CGPath(ellipseIn: dome, transform: nil), white)
            case .cake:
                let body = CGRect(x: r.minX + r.width * 0.15, y: plate.midY, width: r.width * 0.7, height: r.height * 0.5)
                fillStroke(g, CGPath(rect: body, transform: nil), c(255, 248, 235))
                g.setFillColor(c(255, 200, 210))
                g.fill(CGRect(x: body.minX + lw, y: body.midY - body.height * 0.08, width: body.width - lw * 2, height: body.height * 0.16))
                let berry = CGRect(x: body.midX - r.width * 0.12, y: body.maxY - r.height * 0.05, width: r.width * 0.24, height: r.height * 0.24)
                fillStroke(g, CGPath(ellipseIn: berry, transform: nil), c(235, 60, 80))
            default: break
            }
        }
    }

    private static func fillStroke(_ g: CGContext, _ path: CGPath, _ fill: CGColor) {
        g.addPath(path); g.setFillColor(fill); g.fillPath()
        g.addPath(path); g.strokePath()
    }
}
