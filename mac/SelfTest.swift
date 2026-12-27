// RightSnap --self-test: checks the gesture rules, then drives the real thing with synthetic mouse events.
import AppKit

private var fails = 0
private func check(_ name: String, _ ok: Bool, _ detail: String = "") {
    print((ok ? "PASS " : "FAIL ") + name + "  " + detail)
    if !ok { fails += 1 }
}

private func testRules() {
    var log: [String] = []
    let g = Gesture()
    g.onBegin = { log.append("begin") }
    g.onFinish = { log.append("finish \(Int($0.minX)),\(Int($0.minY)) \(Int($0.width))x\(Int($0.height))" + ($1 ? " add" : "")) }
    g.onCancel = { log.append("cancel") }
    g.onClick = { log.append($1 ? "shift-click" : "click") }
    let a = CGPoint(x: 300, y: 250), b = CGPoint(x: 100, y: 100)
    func run(_ steps: [(Gesture.Input, CGPoint)], control: Bool = true, shift: Bool = false) -> [Bool] { log = []; return steps.map { g.handle($0.0, at: $0.1, control: control, shift: shift) } }

    check("rule: plain drag passes", run([(.down, a), (.drag, b), (.up, b)], control: false) == [false, false, false] && log.isEmpty)
    check("rule: Control-drag captures", run([(.down, a), (.drag, b), (.up, b)]) == [true, true, true] && log == ["begin", "finish 100,100 200x150"], "\(log)")
    check("rule: Control-click replays", run([(.down, a), (.up, a)]) == [true, true] && log == ["click"], "\(log)")
    check("rule: wobbly click replays", run([(.down, a), (.drag, CGPoint(x: 308, y: 250)), (.up, CGPoint(x: 307, y: 250))]) == [true, true, true] && log == ["begin", "cancel", "click"], "\(log)")
    check("rule: right-click cancels", run([(.down, a), (.drag, b), (.otherDown, b), (.otherUp, b), (.up, b)]) == [true, true, true, true, true] && log == ["begin", "cancel"], "\(log)")
    check("rule: right-click alone passes", run([(.otherDown, a), (.otherUp, a)]) == [false, false])
    check("rule: Shift adds", run([(.down, a), (.drag, b), (.up, b)], shift: true) == [true, true, true] && log == ["begin", "finish 100,100 200x150 add"], "\(log)")
    check("rule: Control-Shift-click replays", run([(.down, a), (.up, a)], shift: true) == [true, true] && log == ["shift-click"], "\(log)")
    g.paused = true
    check("rule: pause passes", run([(.down, a), (.drag, b), (.up, b)]) == [false, false, false] && log.isEmpty)
}

private final class Halves: NSView {
    override func draw(_ r: NSRect) {
        NSColor.red.setFill(); bounds.fill()
        NSColor.blue.setFill(); NSRect(x: 200, y: 0, width: bounds.width - 200, height: bounds.height).fill()
    }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

private func main<T>(_ f: () -> T) -> T { DispatchQueue.main.sync(execute: f) }
private func pause(_ s: Double) { Thread.sleep(forTimeInterval: s) }

private var holdShift = false

private func mouse(_ type: CGEventType, _ p: CGPoint, control: Bool = true, button: CGMouseButton = .left) {
    let e = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: p, mouseButton: button)!
    e.flags = control ? (holdShift ? [.maskControl, .maskShift] : .maskControl) : []
    e.setIntegerValueField(.mouseEventClickState, value: 1)
    e.post(tap: .cghidEventTap)
    pause(0.02)
}

private func drag(_ a: CGPoint, _ b: CGPoint, control: Bool = true, release: Bool = true) {
    mouse(.leftMouseDown, a, control: control)
    for i in 1...10 { let t = CGFloat(i) / 10; mouse(.leftMouseDragged, CGPoint(x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t), control: control) }
    if release { mouse(.leftMouseUp, b, control: control) }
}

private func clipboardImage() -> NSBitmapImageRep? {
    main { NSImage(pasteboard: .general)?.tiffRepresentation.flatMap { NSBitmapImageRep(data: $0) } }
}

private func checkShot(_ name: String, scale: Int) {
    guard let i = clipboardImage() else { check(name, false, "no image"); return }
    func isRed(_ x: Int) -> Bool { let c = i.colorAt(x: x * scale, y: 75 * scale)!.usingColorSpace(.deviceRGB)!; return c.redComponent > 0.8 && c.blueComponent < 0.35 }
    func isBlue(_ x: Int) -> Bool { let c = i.colorAt(x: x * scale, y: 75 * scale)!.usingColorSpace(.deviceRGB)!; return c.blueComponent > 0.8 && c.redComponent < 0.35 }
    let size = i.pixelsWide == 200 * scale && i.pixelsHigh == 150 * scale
    check(name, size && isRed(3) && isRed(97) && isBlue(102) && isBlue(196), "\(i.pixelsWide)x\(i.pixelsHigh) at \(scale)x")
}

func startSelfTest(_ app: App) {
    setvbuf(stdout, nil, _IONBF, 0)
    testRules()
    Thread.detachNewThread {
        pause(1.5)
        let trusted = AXIsProcessTrusted(), screen = CGPreflightScreenCaptureAccess()
        print("accessibility allowed: \(trusted), screen recording allowed: \(screen), watching mouse: \(main { app.isWatching })")
        if trusted && screen { live(app) } else { print("SKIP live gesture tests: permissions missing") }
        print(fails == 0 ? "ALL PASS" : "FAILS: \(fails)")
        exit(fails == 0 ? 0 : 1)
    }
}

private func live(_ app: App) {
    var lefts = 0, controls = 0
    let scale = main { Int(NSScreen.screens[0].backingScaleFactor) }
    let window: NSWindow = main {
        let w = NSWindow(contentRect: flip(CGRect(x: 200, y: 200, width: 400, height: 300)), styleMask: .borderless, backing: .buffered, defer: false)
        w.level = .floating
        w.contentView = Halves(frame: CGRect(x: 0, y: 0, width: 400, height: 300))
        w.orderFrontRegardless()
        _ = NSEvent.addLocalMonitorForEvents(matching: .leftMouseDown) { e in
            lefts += 1
            if e.modifierFlags.contains(.control) { controls += 1 }
            return e
        }
        return w
    }
    pause(0.6)
    let a = CGPoint(x: 300, y: 250), b = CGPoint(x: 500, y: 400)
    func reset() { main { lefts = 0; controls = 0; _ = NSPasteboard.general.clearContents() } }

    // First, before any click lands in our own test window and activates it.
    func front() -> pid_t? { main { NSWorkspace.shared.frontmostApplication?.processIdentifier } }
    let before = front(), wasActive = main { NSApp.isActive }
    reset(); drag(a, b); pause(0.8)
    check("live: focus not taken", front() == before && main { NSApp.isActive } == wasActive && !wasActive, "active before: \(wasActive)")

    reset(); drag(a, b, control: false); pause(0.3)
    check("live: plain drag reaches app", main { lefts == 1 && app.gesture.phase == .idle }, "\(main { lefts })")
    reset(); mouse(.leftMouseDown, a); mouse(.leftMouseUp, a); pause(0.3)
    check("live: Control-click reaches app", main { lefts == 1 && controls == 1 }, "\(main { lefts })/\(main { controls })")
    reset(); drag(a, b); pause(1.2)
    checkShot("live: Control-drag copies exact area", scale: scale)
    check("live: drag not leaked", main { lefts == 0 })
    reset(); drag(b, a); pause(1.2)
    checkShot("live: backwards drag", scale: scale)
    holdShift = true
    drag(a, b); pause(1.0)
    drag(CGPoint(x: 420, y: 250), CGPoint(x: 520, y: 350)); pause(1.0)
    holdShift = false
    let urls = main { (NSPasteboard.general.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]) ?? [] }
    let sizes = urls.compactMap { (try? Data(contentsOf: $0)).flatMap { NSBitmapImageRep(data: $0) } }.map { "\($0.pixelsWide / scale)x\($0.pixelsHigh / scale)" }
    check("live: Control-Shift-drag groups three", sizes == ["200x150", "200x150", "100x100"], "\(sizes)")
    let text = main { NSPasteboard.general.string(forType: .string) } ?? ""
    check("live: group paths as text", text.split(separator: "\n").map(String.init) == urls.map { $0.path } && urls.count == 3, text.replacingOccurrences(of: "\n", with: " | "))
    drag(a, b); pause(1.0)
    checkShot("live: next normal shot starts fresh", scale: scale)
    check("live: no old files on clipboard", main { NSPasteboard.general.string(forType: .fileURL) == nil && NSPasteboard.general.string(forType: .string) == nil })
    reset(); drag(a, b, release: false)
    for down in [true, false] { let k = CGEvent(keyboardEventSource: nil, virtualKey: 53, keyDown: down)!; k.flags = .maskControl; k.post(tap: .cghidEventTap); pause(0.1) }
    let swallowed = main { app.gesture.phase == .swallow }
    mouse(.leftMouseUp, b); pause(0.8)
    check("live: Esc cancels", swallowed && clipboardImage() == nil)
    main { window.orderOut(nil) }
}
