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
        arrow.appendArc(withCenter: .zero, radius: 5.2, startAngle: 34, endAngle: 90, clockwise: true)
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

private final class MenuSurface: NSView {
    func updateRim() {
        let dark = effectiveAppearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua
        let pixels = window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 1
        let fit = frame.width > 0 && bounds.width > 0 ? frame.width / bounds.width : 1
        layer?.cornerRadius = 10
        layer?.borderWidth = 1 / (pixels * fit)
        layer?.borderColor = (dark ? NSColor.white.withAlphaComponent(0.08) : NSColor.black.withAlphaComponent(0.04)).cgColor
    }
    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        updateRim()
    }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        updateRim()
    }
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
    let activity = ActivityView()
    private var activityReader = ActivityReader()
    private var activityTask: Task<Void,Never>?
    private var activityAccount: String?
    private var activityDue = Date.distantPast

    init(testing: Bool = false) {
        self.testing = testing
        self.options = testing ? Options() : .load()
        super.init()
        pop.behavior = .transient
        pop.delegate = self
        content.view = MenuSurface()
        pop.contentViewController = content
        pop.animates = false
        activity.resize = { [weak self] in self?.paint() }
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
        updateActivity(now)
        if !testing && !pop.isShown && !confirming && !writing && !activity.saving {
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

    private func updateActivity(_ now: Date) {
        guard !testing else { return }
        if activityAccount != nil && (!options.activity || activityAccount != data?.account) {
            activityTask?.cancel(); activityTask = nil
            activityReader = ActivityReader(); activityAccount = nil
            activity.data(nil,"Загрузка…"); activityDue = .distantPast
        }
        guard options.activity, pop.isShown, !settings, !confirming, !writing, !busy, !activity.saving,
              activityTask == nil, activityDue <= now || activityDue.timeIntervalSince(now)>181 else { return }
        guard let id = data?.account else {
            activity.data(nil,"Нет данных аккаунта"); activityDue = now.addingTimeInterval(5); return
        }
        activityAccount = id
        let reader = activityReader
        let showEarly = activity.book.empty
        activityTask = Task { @MainActor [weak self] in
            let worker = Task.detached(priority:.utility) { [weak self] () throws -> UsageBook in
                let profile = try Client().profile(for:id)
                try Task.checkCancellation()
                if showEarly {
                    await self?.showDaily(profile,for:id)
                }
                let home = ProcessInfo.processInfo.environment["CODEX_HOME"].flatMap { $0.isEmpty ? nil : URL(fileURLWithPath:$0) } ??
                    FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex")
                var result = try reader.read(home:home,account:id,profile:profile,cancelled:{ Task.isCancelled })
                result.restore(id)
                return result
            }
            let output = await withTaskCancellationHandler(operation: { await worker.result },onCancel: { worker.cancel() })
            guard let self, !Task.isCancelled, self.activityAccount == id else { return }
            self.activityTask = nil
            switch output {
            case .success(let result):
                self.activity.data(result,"")
                self.activityDue = Date().addingTimeInterval(180)
            case .failure:
                self.activity.data(nil,"Нет данных о расходе")
                self.activityDue = Date().addingTimeInterval(60)
            }
            self.paint()
        }
    }

    @MainActor private func showDaily(_ profile: UsageBook, for id: String) {
        guard options.activity && activityAccount == id && !Task.isCancelled else { return }
        activity.data(profile,"Читаем локальные счётчики…")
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
                if outcome == .success && self.options.activity, let prior { UsageBook.record(prior) }
                self.activityDue = .distantPast
                self.updateActivity(Date())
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
        let dark = content.view.effectiveAppearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua
        func color(_ hex: Int) -> NSColor {
            NSColor(srgbRed:CGFloat((hex>>16)&255)/255,green:CGFloat((hex>>8)&255)/255,blue:CGFloat(hex&255)/255,alpha:1)
        }
        let ink = color(dark ? 0xf0f6fc : 0x1f2328)
        let detail = color(dark ? 0x9198a1 : 0x59636e)
        content.view.wantsLayer = true
        content.view.layer?.backgroundColor = color(dark ? 0x0d1117 : 0xf6f8fa).cgColor
        let width: CGFloat = options.activity && !settings && !confirming ? ActivityView.cardWidth : 278
        let h: CGFloat = Dashboard.buttonHeight, gap: CGFloat = 8
        var rows: [(NSView, CGFloat, CGFloat, CGFloat)] = []
        var y: CGFloat = 12
        func row(_ view: NSView, _ height: CGFloat, space: CGFloat? = nil) {
            rows.append((view, y, width, height))
            y += height + (space ?? gap)
        }
        func label(_ text: String, _ head: Bool = false) {
            let line = NSTextField(wrappingLabelWithString: text)
            line.font = head ? WidgetFont.heading : WidgetFont.body
            line.textColor = head ? ink : detail
            line.preferredMaxLayoutWidth = width
            row(line, max(17, ceil(line.fittingSize.height)), space: head ? 1 : 4)
        }
        func button(_ key: String, _ text: String, _ enabled: Bool = true, _ handler: @escaping (Menu) -> Void) -> Action {
            let control = Action()
            control.bezelStyle = .regularSquare
            control.isBordered = false
            control.wantsLayer = true
            control.layer?.cornerRadius = 6
            control.layer?.backgroundColor = color(key=="accept" ? 0x1f6feb : (dark ? 0x282e36 : 0xffffff)).cgColor
            control.contentTintColor = key=="accept" ? .white : ink
            control.title = text
            control.font = WidgetFont.body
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
                m.updateActivity(Date())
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
            option("activity", "Активность токенов", \.activity)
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
            let five = options.five ? data?.five : nil
            let week = options.week ? data?.week : nil
            let limits = [("5 часов",five),("Неделя",week)].filter { $0.1 != nil }
            if !limits.isEmpty {
                let box = NSView()
                let cardWidth = limits.count==2 ? (width-8)/2 : width
                for (i,pair) in limits.enumerated() {
                    let card = LimitCard(frame:NSRect(x:CGFloat(i)*(cardWidth+8),y:0,width:cardWidth,height:68))
                    card.name = pair.0; card.windowValue = pair.1
                    box.addSubview(card)
                }
                row(box,68,space:8)
            }
            if options.credits, let amount = data?.balance {
                let card = LimitCard()
                card.balance = amount
                row(card,36,space:8)
            }
            if rows.isEmpty && !options.activity { label("Codex Week",true) }
            if options.activity {
                activity.hasFiveHour = five != nil
                row(activity,activity.height)
            }
            if !notice.isEmpty { label(notice) }
            let status = NSTextField(labelWithString:"")
            status.alignment = .center; status.font = WidgetFont.caption; status.textColor = detail
            if busy { status.stringValue = writing ? "Сбрасываем…" : "Обновляем…" }
            else if !error.isEmpty { status.stringValue = error }
            else if let data { fmt.dateFormat = "HH:mm"; status.stringValue = "Обновлено в "+fmt.string(from:data.checked) }
            row(status,17)
            let refresh = button("refresh", "     Обновить данные", !busy) { m in
                m.activityDue = .distantPast
                m.fetch()
            }
            let icon = RefreshGlyph(frame:NSRect(x:width/2-70,y:(h-16)/2,width:16,height:16))
            refresh.addSubview(icon)
            spinner = icon
            if busy && pop.isShown { icon.start() }
            row(refresh,h)
            let count = data?.count.map { "  •  Доступно \($0)" } ?? ""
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
        let screen = item.button?.window?.screen ?? NSScreen.main
        let available = (screen?.visibleFrame.height ?? 900)-35
        let scale = min(1,available/size.height)
        let fitted = NSSize(width:floor(size.width*scale),height:floor(size.height*scale))
        view.setFrameSize(fitted)
        view.bounds = NSRect(origin:.zero,size:size)
        (view as? MenuSurface)?.updateRim()
        for (child, top, w, height) in rows {
            child.frame = NSRect(x: 12, y: size.height - top - height, width: w, height: height)
            view.addSubview(child)
        }
        pop.contentSize = fitted
    }
}
