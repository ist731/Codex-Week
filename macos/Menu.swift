import AppKit
import QuartzCore
import ServiceManagement

// Rotate the path around the centre of its circle. The view and its layer stay
// fixed, regardless of the anchor point chosen by AppKit for a button subview.
final class RefreshGlyph: NSView {
    private var timer: Timer?
    private(set) var angle: CGFloat = 0
    var spinning: Bool { timer?.isValid == true }
    func start() {
        guard !spinning else { return }
        let start = ProcessInfo.processInfo.systemUptime
        let clock = Timer(timeInterval: 1.0 / 60, repeats: true) { [weak self] clock in
            guard let self else { clock.invalidate(); return }
            let elapsed = ProcessInfo.processInfo.systemUptime - start
            self.angle = -2 * .pi * CGFloat(elapsed.truncatingRemainder(dividingBy: 0.9) / 0.9)
            self.needsDisplay = true
        }
        timer = clock
        RunLoop.main.add(clock, forMode: .common)
    }
    func stop() {
        timer?.invalidate()
        timer = nil
        angle = 0
        needsDisplay = true
    }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    func path(at radians: CGFloat) -> NSBezierPath {
        let arrow = NSBezierPath()
        arrow.appendArc(withCenter: .zero, radius: 5.2, startAngle: 146, endAngle: 90, clockwise: true)
        arrow.move(to: NSPoint(x: -2.2, y: 7.0))
        arrow.line(to: NSPoint(x: 0.2, y: 5.2))
        arrow.line(to: NSPoint(x: -2.2, y: 3.1))
        arrow.lineCapStyle = .round
        arrow.lineJoinStyle = .round
        arrow.lineWidth = 1.25
        var transform = AffineTransform(translationByX: bounds.midX, byY: bounds.midY)
        transform.rotate(byRadians: radians)
        arrow.transform(using: transform)
        return arrow
    }
    override func draw(_ dirtyRect: NSRect) {
        NSColor.labelColor.setStroke()
        path(at: angle).stroke()
    }
}

final class Action: NSButton {
    var handler: () -> Void = {}
    @objc func runAction() { if isEnabled { handler() } }
}

final class Menu: NSObject, NSPopoverDelegate {
    let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    let pop = NSPopover()
    let content = NSViewController()
    var options: Options
    var data: Snapshot?
    var notice = "", error = ""
    var settings = false, confirming = false, busy = false, writing = false
    var due = Date.distantPast
    private var nextUpdate = Date().addingTimeInterval(30)
    private var checkingUpdate = false
    private var pendingUpdate: StagedUpdate?
    let testing: Bool
    var timer: Timer?
    var actions = [String: Action]()
    private var spinner: RefreshGlyph?

    init(testing: Bool = false) {
        self.testing = testing
        self.options = testing ? Options() : .load()
        super.init()
        pop.behavior = .transient
        pop.delegate = self
        content.view = NSView()
        pop.contentViewController = content
        pop.animates = false
        item.button?.image = NSImage(systemSymbolName: "terminal", accessibilityDescription: "Codex Week")
        item.button?.imagePosition = .imageLeading
        item.button?.target = self
        item.button?.action = #selector(toggle)
        paint()
        if !testing {
            timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.tick() }
            tick()
        }
    }

    @objc func toggle() {
        if pop.isShown { pop.performClose(nil); return }
        guard let button = item.button else { return }
        paint()
        pop.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
        if busy && pop.isShown { spinner?.start() }
    }

    func popoverDidClose(_ notification: Notification) {
        settings = false
        confirming = false
        notice = ""
        spinner?.stop()
        paint()
    }

    func tick(_ now: Date = Date()) {
        guard !busy else { return }
        if !testing && !pop.isShown && !confirming && !writing {
            if pendingUpdate != nil {
                if applyUpdate() { NSApp.terminate(nil); return }
            } else if !checkingUpdate && (now >= nextUpdate || nextUpdate.timeIntervalSince(now) > 21601) {
                checkingUpdate = true
                Task { @MainActor [weak self] in
                    defer { self?.checkingUpdate = false }
                    do {
                        self?.pendingUpdate = try await StagedUpdate.check()
                        self?.nextUpdate = Date().addingTimeInterval(21600)
                    } catch {
                        self?.nextUpdate = Date().addingTimeInterval(3600)
                    }
                }
            }
        }
        if let snapshot = data, !snapshot.valid(until: now) {
            data = snapshot.cached(now)
            confirming = false
            due = now
            paint()
        }
        if !confirming && (now >= due || due.timeIntervalSince(now) > 181) { fetch() }
    }

    private func applyUpdate() -> Bool {
        guard let update = pendingUpdate else { return false }
        pendingUpdate = nil
        do {
            try update.install(over: Bundle.main.bundleURL, launch: StagedUpdate.launch)
            return true
        } catch {
            notice = "Не удалось обновить приложение. Проверьте права на папку."
            nextUpdate = Date().addingTimeInterval(21600)
            return false
        }
    }

    func fetch(prepare: Bool = false, attempt: Attempt? = nil) {
        guard !busy, !testing else { return }
        let prior = data?.account
        busy = true
        writing = attempt != nil
        confirming = false
        notice = ""
        paint()
        DispatchQueue.global(qos: .utility).async {
            let outcome: ResultMessage? = attempt.map { request in
                do { return try Client().redeem(request) } catch { return .failed }
            }
            let result = Result { try Client().read(details: prepare) }
            DispatchQueue.main.async {
                self.busy = false
                self.writing = false
                switch result {
                case .success(let fresh):
                    self.data = fresh
                    self.error = fresh.hasData ? "" : "Нет данных о лимитах"
                    if prepare && self.pop.isShown && !self.settings {
                        if prior != nil && prior != fresh.account { self.notice = ResultMessage.changed.rawValue }
                        else if fresh.canReset { self.confirming = true }
                        else { self.notice = "Сейчас сброс недоступен." }
                    }
                case .failure(let failure):
                    self.data = attempt == nil ? self.data?.cached(Date()) : nil
                    self.error = (failure as? ClientError) == .missing ? "Проверьте установку Codex CLI" : "Нет связи с Codex"
                }
                if let outcome { self.notice = outcome.rawValue }
                self.due = Date().addingTimeInterval(self.error.isEmpty ? 180 : 60)
                self.paint()
            }
        }
    }

    func startup() {
        guard !testing else { return }
        let service = SMAppService.mainApp
        do {
            switch service.status {
            case .enabled: try service.unregister()
            case .requiresApproval: SMAppService.openSystemSettingsLoginItems()
            default: try service.register()
            }
            if service.status == .requiresApproval { notice = "Разрешите вход в настройках macOS." }
        } catch { notice = "Автозапуск недоступен. Проверьте настройки macOS." }
        paint()
    }

    func paint() {
        let title = NSMutableAttributedString(string: "")
        for (index, part) in (data?.components(options) ?? []).enumerated() {
            title.append(NSAttributedString(string: index == 0 ? " " : " / "))
            title.append(NSAttributedString(string: part.0, attributes: part.1 ? [.foregroundColor: NSColor.systemRed] : [:]))
        }
        item.button?.attributedTitle = title
        item.button?.toolTip = nil
        actions.removeAll()
        spinner?.stop()
        spinner = nil
        let width: CGFloat = 278, h: CGFloat = options.compact ? 26 : 34, gap: CGFloat = options.compact ? 4 : 7
        var rows: [(NSView, CGFloat, CGFloat, CGFloat)] = []
        var y: CGFloat = 12
        func row(_ view: NSView, _ height: CGFloat, space: CGFloat? = nil) {
            rows.append((view, y, width, height))
            y += height + (space ?? gap)
        }
        func label(_ text: String, _ head: Bool = false) {
            let line = NSTextField(wrappingLabelWithString: text)
            line.font = .systemFont(ofSize: head ? 13 : 12, weight: head ? .semibold : .regular)
            line.textColor = head ? .labelColor : .secondaryLabelColor
            line.preferredMaxLayoutWidth = width
            row(line, max(17, ceil(line.fittingSize.height)), space: head ? 1 : 4)
        }
        func button(_ key: String, _ text: String, _ enabled: Bool = true, _ handler: @escaping (Menu) -> Void) -> Action {
            let control = Action()
            control.bezelStyle = .regularSquare
            control.isBordered = false
            control.wantsLayer = true
            control.layer?.cornerRadius = 6
            control.layer?.backgroundColor = NSColor.gray.withAlphaComponent(0.17).cgColor
            control.title = text
            control.font = .systemFont(ofSize: 13)
            control.setAccessibilityLabel(text)
            control.isEnabled = enabled
            control.target = control
            control.action = #selector(Action.runAction)
            control.handler = { [weak self] in if let self { handler(self) } }
            actions[key] = control
            return control
        }
        func toggleButton(_ key: String, _ text: String, _ on: Bool, _ handler: @escaping (Menu) -> Void) -> Action {
            let b = button(key, text, true, handler)
            let control = NSSwitch()
            control.controlSize = .small
            control.state = on ? .on : .off
            control.target = b
            control.action = #selector(Action.runAction)
            control.sizeToFit()
            b.image = nil
            b.title = "   " + text
            b.alignment = .left
            b.setAccessibilityLabel(text + (on ? ", включено" : ", выключено"))
            b.addSubview(control)
            control.translatesAutoresizingMaskIntoConstraints = false
            NSLayoutConstraint.activate([control.trailingAnchor.constraint(equalTo: b.trailingAnchor, constant: -10),
                                         control.centerYAnchor.constraint(equalTo: b.centerYAnchor)])
            return b
        }
        func option(_ key: String, _ text: String, _ path: WritableKeyPath<Options, Bool>) {
            row(toggleButton(key, text, options[keyPath: path]) { m in
                m.options[keyPath: path].toggle()
                if !m.testing { m.options.save() }
                m.paint()
            }, h)
        }
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "ru_RU")
        fmt.dateFormat = "d MMMM 'в' HH:mm"
        func period(_ name: String, _ value: Window?) {
            guard let value else { return }
            label("\(name) · осталось \(value.remaining) %", true)
            if let date = value.reset { label("Сброс " + fmt.string(from: date)) }
        }

        if settings {
            label("Настройки", true)
            y += 7
            option("five", "Лимит на 5 часов", \.five)
            option("week", "Недельный лимит", \.week)
            option("credits", "Баланс кредитов", \.credits)
            option("divider", "Разделитель", \.divider)
            option("compact", "Компактные кнопки", \.compact)
            row(button("done", "Готово") { m in m.settings = false; m.paint() }, h)
        } else if confirming, let snapshot = data {
            label("Сбросить лимиты Codex?", true)
            period("5 часов", snapshot.five)
            period("Неделя", snapshot.week)
            label("Будет потрачен 1 сброс из \(snapshot.count ?? 0). Сбросятся все доступные периоды. Отменить списание нельзя.")
            if let expiration = snapshot.expires { label("Доступен до " + fmt.string(from: expiration)) }
            row(button("accept", "Использовать сброс") { m in
                guard m.confirming, m.pop.isShown, !m.busy, snapshot.canReset, snapshot.valid(until: Date()) else { return }
                m.fetch(attempt: Attempt(snapshot))
            }, h)
            row(button("cancel", "Отмена") { m in m.confirming = false; m.paint() }, h)
        } else {
            if options.five { period("Лимит на 5 часов", data?.five) }
            if options.week { period("Недельный лимит", data?.week) }
            if options.credits, let amount = data?.balance { label("Кредиты · " + amount, true) }
            if rows.isEmpty { label("Codex Week", true) }
            if busy { label(writing ? "Сбрасываем…" : "Обновляем…") }
            else if !error.isEmpty { label(error) }
            else if let data {
                fmt.dateFormat = "HH:mm"
                label("Обновлено в " + fmt.string(from: data.checked) + " · Codex")
            }
            if !notice.isEmpty { label(notice) }
            y += 4
            let refresh = button("refresh", "     Обновить", !busy) { $0.fetch() }
            let icon = RefreshGlyph(frame: NSRect(x: width / 2 - 43, y: (h - 16) / 2, width: 16, height: 16))
            refresh.addSubview(icon)
            spinner = icon
            if busy && pop.isShown { icon.start() }
            row(refresh, h)
            if options.divider {
                let separator = NSBox()
                separator.boxType = .separator
                row(separator, 1)
            }
            let count = data?.count.map { "  ·  Доступно \($0)" } ?? ""
            row(button("reset", "Сбросить лимиты" + count, !busy && data?.canReset == true) { $0.fetch(prepare: true) }, h)
            let container = NSView()
            let login = toggleButton("startup", "Запускать при входе", !testing && SMAppService.mainApp.status == .enabled) { $0.startup() }
            login.frame = NSRect(x: 0, y: 0, width: width - h - gap, height: h)
            container.addSubview(login)
            let gear = button("settings", "", !busy) { m in m.settings = true; m.paint() }
            gear.setAccessibilityLabel("Настройки")
            gear.image = NSImage(systemSymbolName: "gearshape", accessibilityDescription: "Настройки")
            gear.imagePosition = .imageOnly
            gear.frame = NSRect(x: width - h, y: 0, width: h, height: h)
            container.addSubview(gear)
            row(container, h)
            row(button("quit", "Выход", !writing) { m in if !m.testing { NSApp.terminate(nil) } }, h)
        }
        let size = NSSize(width: width + 24, height: y - gap + 12)
        let view = content.view
        view.subviews = []
        view.setFrameSize(size)
        for (child, top, w, height) in rows {
            child.frame = NSRect(x: 12, y: size.height - top - height, width: w, height: height)
            view.addSubview(child)
        }
        pop.contentSize = size
    }
}
