// 家具・食べ物の画像（obj_*.png）をプログラムで描いて書き出す。
// 使い方: swift tools/make_object_art.swift Resources/Sprites
// 鈴の配色（白・淡いラベンダー・#7C94D9・#3D4A8F）に合わせた、やわらかい 2D の絵。背景は透明。
import AppKit
import CoreGraphics

let outDir = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "Resources/Sprites"
let unit: CGFloat = 1000   // 鈴の身長 1.0 に当たるピクセル数（アプリの縮尺比に合わせて大きさを決める）

func c(_ r: Int, _ g: Int, _ b: Int, _ a: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat(r) / 255, green: CGFloat(g) / 255, blue: CGFloat(b) / 255, alpha: a)
}
let line = c(70, 82, 150, 0.85)
let accent = c(124, 148, 217)
let pale = c(219, 230, 255)

func render(_ name: String, w: CGFloat, h: CGFloat, _ draw: (CGContext, CGRect) -> Void) {
    let W = Int(ceil(w)), H = Int(ceil(h))
    let ctx = CGContext(data: nil, width: W, height: H, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.setShouldAntialias(true)
    ctx.interpolationQuality = .high
    ctx.setLineJoin(.round); ctx.setLineCap(.round)
    draw(ctx, CGRect(x: 4, y: 2, width: CGFloat(W) - 8, height: CGFloat(H) - 6))
    let img = ctx.makeImage()!
    let rep = NSBitmapImageRep(cgImage: img)
    let url = URL(fileURLWithPath: outDir).appendingPathComponent("\(name).png")
    try! rep.representation(using: .png, properties: [:])!.write(to: url)
    print("wrote \(url.path) \(W)x\(H)")
}

/// 縦方向のグラデーションで塗って、線で縁取る
func fill(_ g: CGContext, _ p: CGPath, top: CGColor, bottom: CGColor, stroke: CGFloat = 3) {
    g.saveGState()
    g.addPath(p); g.clip()
    let b = p.boundingBox
    let grad = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: [bottom, top] as CFArray, locations: [0, 1])!
    g.drawLinearGradient(grad, start: CGPoint(x: b.midX, y: b.minY), end: CGPoint(x: b.midX, y: b.maxY), options: [])
    g.restoreGState()
    if stroke > 0 { g.addPath(p); g.setStrokeColor(line); g.setLineWidth(stroke); g.strokePath() }
}

func rr(_ r: CGRect, _ rad: CGFloat) -> CGPath { CGPath(roundedRect: r, cornerWidth: rad, cornerHeight: rad, transform: nil) }
func ell(_ r: CGRect) -> CGPath { CGPath(ellipseIn: r, transform: nil) }

/// 光沢（白い半透明のハイライト）
func gloss(_ g: CGContext, _ r: CGRect, alpha: CGFloat = 0.55) {
    g.setFillColor(c(255, 255, 255, alpha)); g.fillEllipse(in: r)
}

// MARK: - 机

render("obj_desk", w: unit * 0.95, h: unit * 0.42) { g, r in
    let woodTop = c(246, 226, 196), woodMid = c(228, 196, 152), woodDark = c(190, 150, 108)
    let topH = r.height * 0.15
    let top = CGRect(x: r.minX, y: r.maxY - topH, width: r.width, height: topH)
    // 脚（奥の 2 本は少し暗く、細く）
    let legW = r.width * 0.055
    for (x, dark) in [(r.minX + r.width * 0.13, true), (r.maxX - r.width * 0.13 - legW, true)] {
        fill(g, rr(CGRect(x: x, y: r.minY + r.height * 0.06, width: legW * 0.8, height: top.minY - r.minY - r.height * 0.06), 4),
             top: dark ? woodDark : woodMid, bottom: c(160, 122, 86), stroke: 2.5)
    }
    for x in [r.minX + r.width * 0.05, r.maxX - r.width * 0.05 - legW] {
        let leg = CGMutablePath()
        leg.move(to: CGPoint(x: x, y: top.minY)); leg.addLine(to: CGPoint(x: x + legW, y: top.minY))
        leg.addLine(to: CGPoint(x: x + legW * 0.82, y: r.minY)); leg.addLine(to: CGPoint(x: x + legW * 0.18, y: r.minY)); leg.closeSubpath()
        fill(g, leg, top: woodMid, bottom: woodDark, stroke: 3)
    }
    // 幕板と引き出し
    let apron = CGRect(x: r.minX + r.width * 0.04, y: top.minY - r.height * 0.17, width: r.width * 0.92, height: r.height * 0.17)
    fill(g, rr(apron, 6), top: woodMid, bottom: woodDark, stroke: 3)
    let drawer = CGRect(x: r.midX - r.width * 0.16, y: apron.minY + apron.height * 0.18, width: r.width * 0.32, height: apron.height * 0.64)
    fill(g, rr(drawer, 6), top: woodTop, bottom: woodMid, stroke: 2.5)
    g.setFillColor(accent); g.fillEllipse(in: CGRect(x: drawer.midX - 7, y: drawer.midY - 7, width: 14, height: 14))
    g.setStrokeColor(line); g.setLineWidth(2); g.strokeEllipse(in: CGRect(x: drawer.midX - 7, y: drawer.midY - 7, width: 14, height: 14))
    // 天板（上面が少し見える）と水色のライン
    fill(g, rr(top, topH * 0.45), top: woodTop, bottom: woodMid, stroke: 3.5)
    g.setStrokeColor(accent); g.setLineWidth(3)
    g.move(to: CGPoint(x: top.minX + 14, y: top.minY + topH * 0.3)); g.addLine(to: CGPoint(x: top.maxX - 14, y: top.minY + topH * 0.3)); g.strokePath()
    g.setFillColor(c(255, 255, 255, 0.5))
    g.fill(CGRect(x: top.minX + 18, y: top.maxY - topH * 0.32, width: top.width * 0.55, height: topH * 0.14))
}

// MARK: - 椅子

render("obj_chair", w: unit * 0.4, h: unit * 0.5) { g, r in
    let wood = c(236, 206, 164), woodDark = c(190, 150, 108)
    let seatY = r.minY + r.height * 0.42
    let legW = r.width * 0.09
    for x in [r.minX + r.width * 0.08, r.maxX - r.width * 0.08 - legW] {
        fill(g, rr(CGRect(x: x, y: r.minY, width: legW, height: seatY - r.minY), 4), top: wood, bottom: woodDark, stroke: 3)
    }
    // 背もたれ
    let back = CGRect(x: r.minX + r.width * 0.1, y: seatY, width: r.width * 0.8, height: r.maxY - seatY)
    let backPath = rr(back, back.width * 0.28)
    fill(g, backPath, top: wood, bottom: woodDark, stroke: 3.5)
    let cushion = back.insetBy(dx: back.width * 0.13, dy: back.height * 0.16).offsetBy(dx: 0, dy: back.height * 0.04)
    fill(g, rr(cushion, cushion.width * 0.28), top: c(236, 242, 255), bottom: c(196, 210, 248), stroke: 2.5)
    g.setFillColor(accent)
    for (dx, dy) in [(-0.22, 0.15), (0.22, 0.15), (-0.22, -0.18), (0.22, -0.18)] {
        g.fillEllipse(in: CGRect(x: cushion.midX + cushion.width * dx - 4, y: cushion.midY + cushion.height * dy - 4, width: 8, height: 8))
    }
    // 座面
    let seat = CGRect(x: r.minX, y: seatY - r.height * 0.07, width: r.width, height: r.height * 0.13)
    fill(g, rr(seat, seat.height * 0.45), top: c(170, 190, 240), bottom: accent, stroke: 3.5)
    gloss(g, CGRect(x: seat.minX + seat.width * 0.12, y: seat.maxY - seat.height * 0.42, width: seat.width * 0.35, height: seat.height * 0.22), alpha: 0.5)
}

// MARK: - 食べ物の共通部品

/// 白いお皿（楕円）。ふちに紺の細い線
func plate(_ g: CGContext, _ r: CGRect) {
    fill(g, ell(r), top: c(255, 255, 255), bottom: c(226, 233, 250), stroke: 3)
    g.setStrokeColor(accent.copy(alpha: 0.7)!); g.setLineWidth(2)
    g.strokeEllipse(in: r.insetBy(dx: r.width * 0.06, dy: r.height * 0.16))
}

render("obj_sushi", w: unit * 0.28, h: unit * 0.15) { g, r in
    let p = CGRect(x: r.minX, y: r.minY, width: r.width, height: r.height * 0.36)
    plate(g, p)
    for i in 0..<2 {
        let w = r.width * 0.38, x = r.minX + r.width * (0.08 + 0.46 * CGFloat(i))
        let rice = CGRect(x: x, y: p.midY - r.height * 0.02, width: w, height: r.height * 0.36)
        fill(g, rr(rice, rice.height * 0.45), top: c(255, 255, 255), bottom: c(232, 236, 246), stroke: 2.5)
        g.setFillColor(c(210, 215, 230))
        for k in 0..<5 { g.fillEllipse(in: CGRect(x: rice.minX + rice.width * (0.15 + 0.16 * CGFloat(k)), y: rice.minY + rice.height * 0.25, width: 5, height: 3.5)) }
        let fish = CGRect(x: x - w * 0.06, y: rice.maxY - rice.height * 0.42, width: w * 1.12, height: rice.height * 0.66)
        let (ft, fb) = i == 0 ? (c(255, 170, 130), c(240, 120, 90)) : (c(236, 90, 100), c(200, 50, 70))
        fill(g, rr(fish, fish.height * 0.48), top: ft, bottom: fb, stroke: 2.5)
        if i == 0 {
            g.setStrokeColor(c(255, 235, 220, 0.9)); g.setLineWidth(3)
            for k in 0..<3 {
                let fx = fish.minX + fish.width * (0.28 + 0.22 * CGFloat(k))
                g.move(to: CGPoint(x: fx - 6, y: fish.minY + 5)); g.addLine(to: CGPoint(x: fx + 6, y: fish.maxY - 5))
            }
            g.strokePath()
        }
        gloss(g, CGRect(x: fish.minX + fish.width * 0.15, y: fish.maxY - fish.height * 0.4, width: fish.width * 0.3, height: fish.height * 0.18))
    }
}

render("obj_meat", w: unit * 0.28, h: unit * 0.15) { g, r in
    let p = CGRect(x: r.minX, y: r.minY, width: r.width, height: r.height * 0.42)
    plate(g, p)
    let steak = CGRect(x: r.minX + r.width * 0.1, y: p.midY - r.height * 0.05, width: r.width * 0.6, height: r.height * 0.55)
    fill(g, ell(steak), top: c(176, 104, 68), bottom: c(128, 70, 44), stroke: 2.5)
    g.setStrokeColor(c(90, 46, 26, 0.85)); g.setLineWidth(4)
    for k in 0..<3 {
        let x = steak.minX + steak.width * (0.3 + 0.2 * CGFloat(k))
        g.move(to: CGPoint(x: x - steak.width * 0.08, y: steak.minY + steak.height * 0.25))
        g.addLine(to: CGPoint(x: x + steak.width * 0.08, y: steak.maxY - steak.height * 0.25))
    }
    g.strokePath()
    gloss(g, CGRect(x: steak.minX + steak.width * 0.18, y: steak.maxY - steak.height * 0.32, width: steak.width * 0.3, height: steak.height * 0.14), alpha: 0.35)
    // 付け合わせ（ブロッコリーとにんじん）
    let br = CGRect(x: steak.maxX - r.width * 0.02, y: p.midY, width: r.width * 0.2, height: r.height * 0.36)
    for (dx, dy) in [(0.0, 0.2), (0.35, 0.35), (0.6, 0.15)] {
        fill(g, ell(CGRect(x: br.minX + br.width * dx, y: br.minY + br.height * dy, width: br.width * 0.5, height: br.height * 0.6)),
             top: c(140, 200, 120), bottom: c(90, 160, 80), stroke: 2)
    }
    let carrot = CGMutablePath()
    carrot.move(to: CGPoint(x: br.minX - r.width * 0.02, y: p.midY - r.height * 0.02))
    carrot.addLine(to: CGPoint(x: br.maxX, y: p.midY + r.height * 0.02))
    carrot.addLine(to: CGPoint(x: br.minX + r.width * 0.02, y: p.midY + r.height * 0.1)); carrot.closeSubpath()
    fill(g, carrot, top: c(255, 170, 90), bottom: c(240, 130, 60), stroke: 2)
}

render("obj_rice", w: unit * 0.28, h: unit * 0.15) { g, r in
    let bowl = CGRect(x: r.minX + r.width * 0.18, y: r.minY, width: r.width * 0.64, height: r.height * 0.46)
    // ご飯の山（茶わんの縁より上）
    let dome = CGRect(x: bowl.minX + bowl.width * 0.02, y: bowl.maxY - r.height * 0.28, width: bowl.width * 0.96, height: r.height * 0.8)
    fill(g, ell(dome), top: c(255, 255, 255), bottom: c(234, 238, 248), stroke: 2.5)
    g.setFillColor(c(214, 220, 236))
    for k in 0..<9 {
        let fx = dome.minX + dome.width * (0.15 + 0.08 * CGFloat(k)), fy = dome.midY + dome.height * (k % 2 == 0 ? 0.12 : -0.02)
        g.fillEllipse(in: CGRect(x: fx, y: fy, width: 6, height: 4))
    }
    gloss(g, CGRect(x: dome.minX + dome.width * 0.25, y: dome.maxY - dome.height * 0.3, width: dome.width * 0.3, height: dome.height * 0.15), alpha: 0.8)
    // 茶わん
    let b = CGMutablePath()
    b.move(to: CGPoint(x: bowl.minX, y: bowl.maxY))
    b.addCurve(to: CGPoint(x: bowl.midX - bowl.width * 0.18, y: bowl.minY + bowl.height * 0.12),
               control1: CGPoint(x: bowl.minX, y: bowl.midY), control2: CGPoint(x: bowl.minX + bowl.width * 0.15, y: bowl.minY + bowl.height * 0.12))
    b.addLine(to: CGPoint(x: bowl.midX + bowl.width * 0.18, y: bowl.minY + bowl.height * 0.12))
    b.addCurve(to: CGPoint(x: bowl.maxX, y: bowl.maxY),
               control1: CGPoint(x: bowl.maxX - bowl.width * 0.15, y: bowl.minY + bowl.height * 0.12), control2: CGPoint(x: bowl.maxX, y: bowl.midY))
    b.closeSubpath()
    fill(g, b, top: c(255, 255, 255), bottom: c(222, 230, 252), stroke: 3)
    fill(g, rr(CGRect(x: bowl.midX - bowl.width * 0.2, y: bowl.minY, width: bowl.width * 0.4, height: bowl.height * 0.14), 4),
         top: c(236, 242, 255), bottom: c(200, 212, 245), stroke: 2.5)
    // 水色の波模様
    g.saveGState(); g.addPath(b); g.clip()
    g.setStrokeColor(accent); g.setLineWidth(3)
    let wy = bowl.minY + bowl.height * 0.55
    g.move(to: CGPoint(x: bowl.minX, y: wy))
    var x = bowl.minX
    while x < bowl.maxX { g.addQuadCurve(to: CGPoint(x: x + 20, y: wy), control: CGPoint(x: x + 10, y: wy + 9)); x += 20 }
    g.strokePath(); g.restoreGState()
}

render("obj_cake", w: unit * 0.22, h: unit * 0.17) { g, r in
    let p = CGRect(x: r.minX, y: r.minY, width: r.width, height: r.height * 0.3)
    plate(g, p)
    let body = CGRect(x: r.minX + r.width * 0.16, y: p.midY - r.height * 0.02, width: r.width * 0.68, height: r.height * 0.46)
    let slice = CGMutablePath()
    slice.move(to: CGPoint(x: body.minX, y: body.minY)); slice.addLine(to: CGPoint(x: body.maxX, y: body.minY))
    slice.addLine(to: CGPoint(x: body.maxX, y: body.maxY - body.height * 0.1))
    slice.addQuadCurve(to: CGPoint(x: body.minX, y: body.maxY), control: CGPoint(x: body.midX, y: body.maxY + body.height * 0.05))
    slice.closeSubpath()
    fill(g, slice, top: c(255, 252, 244), bottom: c(250, 236, 214), stroke: 3)
    // スポンジとクリームといちごの層
    g.saveGState(); g.addPath(slice); g.clip()
    g.setFillColor(c(250, 220, 160)); g.fill(CGRect(x: body.minX, y: body.minY + body.height * 0.08, width: body.width, height: body.height * 0.22))
    g.fill(CGRect(x: body.minX, y: body.minY + body.height * 0.56, width: body.width, height: body.height * 0.2))
    g.setFillColor(c(240, 80, 100))
    for k in 0..<4 { g.fillEllipse(in: CGRect(x: body.minX + body.width * (0.06 + 0.24 * CGFloat(k)), y: body.minY + body.height * 0.35, width: body.width * 0.17, height: body.height * 0.16)) }
    g.restoreGState()
    g.addPath(slice); g.setStrokeColor(line); g.setLineWidth(3); g.strokePath()
    // 上のいちご
    let berry = CGMutablePath()
    let bx = body.midX, by = body.maxY - body.height * 0.02, bw = r.width * 0.2
    berry.move(to: CGPoint(x: bx, y: by))
    berry.addCurve(to: CGPoint(x: bx, y: by + bw * 1.05), control1: CGPoint(x: bx - bw * 0.75, y: by + bw * 0.1), control2: CGPoint(x: bx - bw * 0.55, y: by + bw * 1.05))
    berry.addCurve(to: CGPoint(x: bx, y: by), control1: CGPoint(x: bx + bw * 0.55, y: by + bw * 1.05), control2: CGPoint(x: bx + bw * 0.75, y: by + bw * 0.1))
    fill(g, berry, top: c(250, 90, 110), bottom: c(210, 40, 70), stroke: 2.5)
    g.setFillColor(c(255, 230, 150))
    for (dx, dy) in [(-0.2, 0.4), (0.18, 0.5), (0.0, 0.7), (-0.05, 0.25)] { g.fillEllipse(in: CGRect(x: bx + bw * dx - 2, y: by + bw * dy, width: 4, height: 5)) }
    fill(g, ell(CGRect(x: bx - bw * 0.35, y: by + bw * 0.9, width: bw * 0.7, height: bw * 0.3)), top: c(140, 200, 120), bottom: c(90, 160, 80), stroke: 2)
}

render("obj_drink", w: unit * 0.13, h: unit * 0.2) { g, r in
    let glass = CGRect(x: r.minX + r.width * 0.1, y: r.minY, width: r.width * 0.7, height: r.height * 0.72)
    let gp = rr(glass, 10)
    // ストロー（後ろ）
    g.saveGState()
    g.setLineWidth(r.width * 0.09); g.setStrokeColor(c(255, 160, 185))
    let s0 = CGPoint(x: glass.midX + glass.width * 0.05, y: glass.minY + glass.height * 0.3), s1 = CGPoint(x: glass.maxX + r.width * 0.05, y: r.maxY - 4)
    g.move(to: s0); g.addLine(to: s1); g.strokePath()
    g.setLineWidth(r.width * 0.035); g.setStrokeColor(c(255, 255, 255))
    g.setLineDash(phase: 0, lengths: [10, 10]); g.move(to: s0); g.addLine(to: s1); g.strokePath()
    g.restoreGState()
    // ソーダ
    g.saveGState(); g.addPath(gp); g.clip()
    let level = glass.minY + glass.height * 0.85
    fill(g, CGPath(rect: CGRect(x: glass.minX, y: glass.minY, width: glass.width, height: level - glass.minY), transform: nil),
         top: c(196, 230, 255), bottom: c(130, 190, 245), stroke: 0)
    g.setFillColor(c(255, 255, 255, 0.75))
    for (dx, dy, s) in [(0.25, 0.2, 7.0), (0.6, 0.35, 5.0), (0.4, 0.55, 6.0), (0.7, 0.65, 4.0), (0.3, 0.72, 4.0)] {
        g.fillEllipse(in: CGRect(x: glass.minX + glass.width * dx, y: glass.minY + glass.height * dy, width: s, height: s))
    }
    for (dx, dy) in [(0.12, 0.66), (0.45, 0.62)] {
        let ice = CGRect(x: glass.minX + glass.width * dx, y: glass.minY + glass.height * dy, width: glass.width * 0.36, height: glass.width * 0.32)
        fill(g, rr(ice, 5), top: c(255, 255, 255, 0.9), bottom: c(220, 240, 255, 0.8), stroke: 1.5)
    }
    g.restoreGState()
    // グラス（つや）
    g.setFillColor(c(255, 255, 255, 0.18)); g.addPath(gp); g.fillPath()
    g.addPath(gp); g.setStrokeColor(line); g.setLineWidth(3); g.strokePath()
    g.setFillColor(c(255, 255, 255, 0.6))
    g.fill(CGRect(x: glass.minX + glass.width * 0.12, y: glass.minY + glass.height * 0.15, width: glass.width * 0.1, height: glass.height * 0.6))
}
