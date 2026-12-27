// RightSnap for Mac: hold Control, drag, release -> the area is on the clipboard.
// Control-Shift-drag adds to the group, so one paste gives every picture.
import AppKit
import Carbon.HIToolbox
import ServiceManagement

// MARK: - Gesture logic (no system calls, so it can be tested on its own)

final class Gesture {
    enum Phase { case idle, pending, dragging, swallow }
    enum Input { case down, drag, up, otherDown, otherUp }

    var paused = false
    private(set) var phase = Phase.idle
    private var start = CGPoint.zero
    private var shift = false
    private var eatOtherUp = false

    var onBegin: () -> Void = {}
    var onSelect: (CGRect) -> Void = { _ in }
    var onFinish: (CGRect, Bool) -> Void = { _, _ in }
    var onCancel: () -> Void = {}
    var onClick: (CGPoint, Bool) -> Void = { _, _ in }

    static func area(_ a: CGPoint, _ b: CGPoint) -> CGRect {
        CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
    }

    func cancel() {
        guard phase == .dragging else { return }
        phase = .swallow
        onCancel()
    }

    /// Returns true when the event must not reach other apps.
    func handle(_ input: Input, at p: CGPoint, control: Bool, shift: Bool = false) -> Bool {
        switch input {
        case .down:
            if phase == .dragging { onCancel() } // a mouse-up went missing
            guard !paused, control else { phase = .idle; return false }
            start = p
            self.shift = shift
            phase = .pending
            return true
        case .drag:
            if phase == .pending, abs(p.x - start.x) > 6 || abs(p.y - start.y) > 6 {
                phase = .dragging
                onBegin()
            }
            if phase == .dragging { onSelect(Gesture.area(start, p)) }
            return phase != .idle
        case .up:
            let was = phase
            phase = .idle
            switch was {
            case .idle: return false
            case .pending: onClick(start, self.shift)
            case .dragging:
                let r = Gesture.area(start, p)
                if r.width < 10 && r.height < 10 { onCancel(); onClick(start, self.shift) }
                else if r.width < 3 || r.height < 3 { onCancel() }
                else { onFinish(r, self.shift) }
            case .swallow: break
            }
            return true
        case .otherDown:
            guard phase == .dragging else { return false }
            eatOtherUp = true
            cancel()
            return true
        case .otherUp:
            defer { eatOtherUp = false }
            return eatOtherUp
        }
    }
}

// MARK: - Windows that never take focus

/// Mouse events use a top-left origin; windows use bottom-left of the main screen.
func flip(_ r: CGRect) -> CGRect {
    let h = NSScreen.screens.first?.frame.height ?? 0
    return CGRect(x: r.minX, y: h - r.maxY, width: r.width, height: r.height)
}

func quietPanel(_ frame: CGRect) -> NSPanel {
    let p = NSPanel(contentRect: frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    p.isReleasedWhenClosed = false
    p.level = .screenSaver
    p.isOpaque = false
    p.backgroundColor = .clear
    p.hasShadow = false
    p.hidesOnDeactivate = false
    p.ignoresMouseEvents = true
    p.animationBehavior = .none
    p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
    p.setFrame(frame, display: false)
    return p
}

/// Four dark layers around a clear hole: moving layers is far cheaper than redrawing the screen.
final class Overlay {
    private var panels: [(panel: NSPanel, dims: [CALayer], edge: CALayer)] = []

    init() {
        for screen in NSScreen.screens {
            let panel = quietPanel(screen.frame)
            let view = NSView(frame: CGRect(origin: .zero, size: screen.frame.size))
            view.wantsLayer = true
            panel.contentView = view
            let dims = (0..<4).map { _ -> CALayer in
                let l = CALayer()
                l.backgroundColor = NSColor.black.withAlphaComponent(0.35).cgColor
                view.layer?.addSublayer(l)
                return l
            }
            let edge = CALayer()
            edge.borderColor = NSColor.white.cgColor
            edge.borderWidth = 1
            view.layer?.addSublayer(edge)
            panels.append((panel, dims, edge))
        }
        select(.zero)
        panels.forEach { $0.panel.orderFrontRegardless() }
    }

    func select(_ area: CGRect) {
        let global = flip(area)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        for (panel, dims, edge) in panels {
            let full = CGRect(origin: .zero, size: panel.frame.size)
            let local = global.offsetBy(dx: -panel.frame.minX, dy: -panel.frame.minY)
            var hole = local.intersection(full)
            if hole.isNull || hole.isEmpty { hole = .zero }
            dims[0].frame = CGRect(x: 0, y: hole.maxY, width: full.width, height: full.height - hole.maxY)
            dims[1].frame = CGRect(x: 0, y: 0, width: full.width, height: hole.minY)
            dims[2].frame = CGRect(x: 0, y: hole.minY, width: hole.minX, height: hole.height)
            dims[3].frame = CGRect(x: hole.maxX, y: hole.minY, width: full.width - hole.maxX, height: hole.height)
            edge.isHidden = hole == .zero
            edge.frame = local.insetBy(dx: -1, dy: -1)
        }
        CATransaction.commit()
    }

    func close() { panels.forEach { $0.panel.orderOut(nil) }; panels = [] }
}

final class Toast {
    private var panel: NSPanel?
    private var hide: DispatchWorkItem?

    func show(_ text: String, seconds: Double, success: Bool = false) {
        close()
        let font = NSFont.systemFont(ofSize: success ? 18 : 13, weight: .semibold)
        let words = NSMutableAttributedString()
        if success { words.append(NSAttributedString(string: "\u{2713}  ", attributes: [.font: font, .foregroundColor: NSColor.systemGreen])) }
        words.append(NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: NSColor.white]))
        let label = NSTextField(labelWithAttributedString: words)
        label.sizeToFit()
        let size = CGSize(width: label.frame.width + 32, height: label.frame.height + 20)
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { $0.frame.contains(mouse) } ?? NSScreen.main
        let area = screen?.visibleFrame ?? .zero
        let x = max(area.minX, min(mouse.x + 14, area.maxX - size.width))
        let y = max(area.minY, min(mouse.y - 14 - size.height, area.maxY - size.height))
        let p = quietPanel(CGRect(origin: CGPoint(x: x, y: y), size: size))
        let view = NSView(frame: CGRect(origin: .zero, size: size))
        view.wantsLayer = true
        view.layer?.backgroundColor = NSColor(white: 0.11, alpha: 1).cgColor
        view.layer?.cornerRadius = 7
        label.setFrameOrigin(CGPoint(x: 16, y: 10))
        view.addSubview(label)
        p.contentView = view
        p.orderFrontRegardless()
        panel = p
        let work = DispatchWorkItem { [weak self] in self?.close() }
        hide = work
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: work)
    }

    func close() { hide?.cancel(); hide = nil; panel?.orderOut(nil); panel = nil }
}

// MARK: - App

let ourMark: Int64 = 0x52534E50 // marks clicks we replay ourselves

final class App: NSObject, NSApplicationDelegate {
    let gesture = Gesture()
    let toast = Toast()
    private var overlay: Overlay?
    private var tap: CFMachPort?
    private var item: NSStatusItem?
    private var escKeys: [EventHotKeyRef] = []
    private var snapKey: EventHotKeyRef?
    var askForPermissions = true

    func applicationDidFinishLaunching(_ note: Notification) {
        gesture.onBegin = { [unowned self] in toast.close(); overlay?.close(); overlay = Overlay(); grabEsc() }
        gesture.onSelect = { [unowned self] in overlay?.select($0) }
        gesture.onCancel = { [unowned self] in endSelection() }
        gesture.onFinish = { [unowned self] in endSelection(); capture($0, add: $1) }
        gesture.onClick = { App.replayClick(at: $0, shift: $1) }
        deleteOldGroups()
        makeMenu()
        installHotKeys()
        if askForPermissions {
            if !CGPreflightScreenCaptureAccess() { CGRequestScreenCaptureAccess() }
            _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
        }
        waitForTap()
    }

    /// Starts working the moment Accessibility is allowed, without a relaunch.
    private func waitForTap() {
        if AXIsProcessTrusted(), startTap() { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in self?.waitForTap() }
    }

    var isWatching: Bool { tap != nil }

    private func startTap() -> Bool {
        // Mouse buttons only. Keystrokes are never watched.
        let types: [CGEventType] = [.leftMouseDown, .leftMouseDragged, .leftMouseUp, .rightMouseDown, .rightMouseUp]
        let mask = types.reduce(CGEventMask(0)) { $0 | (CGEventMask(1) << CGEventMask($1.rawValue)) }
        let callback: CGEventTapCallBack = { _, type, event, info in
            let app = Unmanaged<App>.fromOpaque(info!).takeUnretainedValue()
            return app.filter(type, event) ? nil : Unmanaged.passUnretained(event)
        }
        guard let port = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                           eventsOfInterest: mask, callback: callback,
                                           userInfo: Unmanaged.passUnretained(self).toOpaque()) else { return false }
        tap = port
        CFRunLoopAddSource(CFRunLoopGetMain(), CFMachPortCreateRunLoopSource(nil, port, 0), .commonModes)
        CGEvent.tapEnable(tap: port, enable: true)
        return true
    }

    private func filter(_ type: CGEventType, _ event: CGEvent) -> Bool {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap = tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return false
        }
        if event.getIntegerValueField(.eventSourceUserData) == ourMark { return false }
        let f = event.flags
        let control = f.contains(.maskControl) && f.isDisjoint(with: [.maskAlternate, .maskCommand])
        let input: Gesture.Input
        switch type {
        case .leftMouseDown: input = .down
        case .leftMouseDragged: input = .drag
        case .leftMouseUp: input = .up
        case .rightMouseDown: input = .otherDown
        case .rightMouseUp: input = .otherUp
        default: return false
        }
        return gesture.handle(input, at: event.location, control: control, shift: f.contains(.maskShift))
    }

    /// It was a Control-click, not a drag: hand it to the app underneath.
    private static func replayClick(at p: CGPoint, shift: Bool) {
        for type in [CGEventType.leftMouseDown, .leftMouseUp] {
            guard let e = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: p, mouseButton: .left) else { continue }
            e.flags = shift ? [.maskControl, .maskShift] : .maskControl
            e.setIntegerValueField(.mouseEventClickState, value: 1)
            e.setIntegerValueField(.eventSourceUserData, value: ourMark)
            e.post(tap: .cgSessionEventTap)
        }
    }

    private func endSelection() {
        escKeys.forEach { UnregisterEventHotKey($0) }
        escKeys = []
        overlay?.close()
        overlay = nil
    }

    private func capture(_ r: CGRect, add: Bool) {
        guard CGPreflightScreenCaptureAccess() else {
            CGRequestScreenCaptureAccess()
            toast.show("Allow Screen Recording for RightSnap, then reopen it", seconds: 5)
            return
        }
        let i = r.integral
        // A moment for the dark overlay to leave the screen.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { [weak self] in
            self?.screencapture(["-x", "-R\(Int(i.minX)),\(Int(i.minY)),\(Int(i.width)),\(Int(i.height))"], add: add)
        }
    }

    private let folder = FileManager.default.temporaryDirectory.appendingPathComponent("RightSnap")
    private var group: [Data] = []
    private var lastShot = Date.distantPast

    private func deleteOldGroups() {
        let fm = FileManager.default
        for url in (try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.creationDateKey])) ?? [] {
            let made = (try? url.resourceValues(forKeys: [.creationDateKey]))?.creationDate ?? Date()
            if made < Date(timeIntervalSinceNow: -86400) { try? fm.removeItem(at: url) }
        }
    }

    private func copy(_ png: Data, add: Bool) throws {
        if !add || Date().timeIntervalSince(lastShot) > 600 { group = [] }
        group.append(png)
        lastShot = Date()
        let board = NSPasteboard.general
        if group.count == 1 {
            board.clearContents()
            guard let image = NSImage(data: png), let tiff = image.tiffRepresentation else { throw CocoaError(.fileReadCorruptFile) }
            board.declareTypes([.png, .tiff], owner: nil)
            board.setData(png, forType: .png)
            board.setData(tiff, forType: .tiff)
        } else {
            // One item per picture: a file for most apps, its path as text for terminals.
            let dir = folder.appendingPathComponent(UUID().uuidString)
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            var items: [NSPasteboardItem] = []
            for (n, data) in group.enumerated() {
                let url = dir.appendingPathComponent("screenshot-\(n + 1).png")
                try data.write(to: url)
                let item = NSPasteboardItem()
                item.setString(url.absoluteString, forType: .fileURL)
                item.setString(url.path, forType: .string)
                items.append(item)
            }
            board.clearContents()
            guard board.writeObjects(items) else { throw CocoaError(.fileWriteUnknown) }
        }
        toast.show(group.count == 1 ? "Copied" : "\(group.count) copied", seconds: 1.5, success: true)
    }

    private func screencapture(_ args: [String], add: Bool = false, interactive: Bool = false) {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let file = folder.appendingPathComponent(UUID().uuidString + ".png")
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        p.arguments = args + [file.path]
        p.terminationHandler = { _ in
            DispatchQueue.main.async { [weak self] in
                defer { try? FileManager.default.removeItem(at: file) }
                do { try self?.copy(Data(contentsOf: file), add: add) }
                catch { if !interactive { self?.toast.show("Copy failed, try again", seconds: 2.5) } } // no file: the person pressed Esc
            }
        }
        do { try p.run() } catch { toast.show("Copy failed, try again", seconds: 2.5) }
    }

    // MARK: Shortcuts

    private func installHotKeys() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, info in
            var id = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &id)
            let app = Unmanaged<App>.fromOpaque(info!).takeUnretainedValue()
            if id.id == 1 { app.snap() } else { app.gesture.cancel() }
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), nil)
        snapKey = hotKey(kVK_ANSI_S, controlKey | optionKey, 1)
    }

    private func hotKey(_ key: Int, _ mods: Int, _ id: UInt32) -> EventHotKeyRef? {
        var ref: EventHotKeyRef?
        RegisterEventHotKey(UInt32(key), UInt32(mods), EventHotKeyID(signature: OSType(0x52534E50), id: id),
                            GetApplicationEventTarget(), 0, &ref)
        return ref
    }

    /// Esc belongs to us only while a selection is open.
    private func grabEsc() { escKeys = [hotKey(kVK_Escape, 0, 2), hotKey(kVK_Escape, controlKey, 3)].compactMap { $0 } }

    // MARK: Menu

    private func makeMenu() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "rectangle.dashed", accessibilityDescription: "RightSnap")
        item.button?.toolTip = "RightSnap: hold Control and drag"
        let menu = NSMenu()
        func add(_ title: String, _ action: Selector) -> NSMenuItem {
            let m = NSMenuItem(title: title, action: action, keyEquivalent: "")
            m.target = self
            menu.addItem(m)
            return m
        }
        _ = add("Take Screenshot (Control-Option-S)", #selector(snap))
        _ = add("Pause", #selector(togglePause(_:)))
        add("Start at Login", #selector(toggleLogin(_:))).state = SMAppService.mainApp.status == .enabled ? .on : .off
        menu.addItem(.separator())
        _ = add("Quit", #selector(quit))
        item.menu = menu
        self.item = item
    }

    @objc func snap() { toast.close(); screencapture(["-i"], interactive: true) }
    @objc private func togglePause(_ m: NSMenuItem) { gesture.paused.toggle(); m.state = gesture.paused ? .on : .off }
    @objc private func quit() { NSApp.terminate(nil) }
    @objc private func toggleLogin(_ m: NSMenuItem) {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() } else { try SMAppService.mainApp.register() }
        } catch { toast.show("Could not change the login setting", seconds: 3) }
        m.state = SMAppService.mainApp.status == .enabled ? .on : .off
    }
}

// MARK: - Start

let app = App()
NSApplication.shared.setActivationPolicy(.accessory)
if CommandLine.arguments.contains("--self-test") {
    app.askForPermissions = false
    startSelfTest(app)
}
NSApplication.shared.delegate = app
NSApplication.shared.run()
