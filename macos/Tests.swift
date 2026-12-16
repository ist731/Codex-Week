import AppKit

func runTests() throws {
    var total = 0
    func check(_ value: Bool, _ why: String = #function, line: Int = #line) {
        total += 1
        if !value { fatalError("\(why) at \(line)") }
    }
    let future = Int(Date().timeIntervalSince1970) + 3600
    let sample = """
    {"accountId":"A","rateLimitsByLimitId":{"codex":{"limitId":"codex",
    "secondary":{"windowDurationMins":300,"usedPercent":92,"resetsAt":\(future)},
    "primary":{"windowDurationMins":10080,"usedPercent":32,"resetsAt":\(future+1000)},
    "credits":{"balance":"47.50","unlimited":false}}},
    "rateLimitResetCredits":{"availableCount":2,"credits":[
    {"id":"late","status":"available","resetType":"codexRateLimits","expiresAt":\(future+1)},
    {"id":"early","status":"available","resetType":"codexRateLimits","expiresAt":\(future)}]}}
    """.replacingOccurrences(of: "\n", with: "")
    let bytes = Data(sample.utf8)
    let s = try Snapshot(bytes)
    check(s.five?.remaining == 8 && s.week?.remaining == 68)
    check(s.balance == "47,5" && s.ticket == "early" && s.canReset)
    check(s.components(Options()).map { $0.0 }.joined(separator: " / ") == "8% / 68%")
    check(s.components(Options())[0].1 && !s.components(Options())[1].1)
    check(s.cached(Date())?.canReset == false && s.cached(Date().addingTimeInterval(901)) == nil)
    check(!s.valid(until: Date().addingTimeInterval(-3)))
    for used in -3...103 {
        for minutes in [300, 10080, 120] {
            let item = try Snapshot(Data("""
            {"rateLimits":{"primary":{"usedPercent":\(used),"windowDurationMins":\(minutes)}}}
            """.utf8))
            let value = max(0, min(100, 100 - used))
            check(item.five?.remaining == (minutes == 300 ? value : nil))
            check(item.week?.remaining == (minutes == 10080 ? value : nil))
        }
    }
    for (raw, expected) in [("0","0"), ("0.001","<0,01"), ("004.150","4,15"), ("-1",nil), ("err",nil), ("1e3",nil)] {
        check(Reading.Credits(balance: raw, unlimited: false).display == expected)
    }
    check(Reading.Credits(balance: nil, unlimited: true).display == "∞")
    let expired = try Snapshot(bytes, now: Date(timeIntervalSince1970: Double(future)))
    check(expired.five == nil && expired.week != nil && expired.ticket == "late")
    check((try? Snapshot(Data("not json".utf8))) == nil)
    let unknown = try Snapshot(Data(#"{"rateLimits":{"limitId":"other","credits":{"balance":"1"}}}"#.utf8))
    check(!unknown.hasData)
    for (old, new) in [("\"A\"", "\"B\""), ("early","other"), (":2,",":1,"), (":92,",":4,"), ("10080","44")] {
        let changed = Data(sample.replacingOccurrences(of: old, with: new).utf8)
        var calls = 0
        let result = Attempt(s).apply { _, _ in calls += 1; return changed }
        check(result == .changed && calls == 1)
    }
    for (outcome, expected) in [("reset",ResultMessage.success), ("alreadyRedeemed",.success),
                                ("noCredit",.empty), ("nothingToReset",.nothing), ("other",.unknown), ("timeout",.unknown)] {
        let request = Attempt(s)
        var calls = 0
        let result = request.apply { method, args in
            calls += 1
            if calls == 1 { check(method == "account/rateLimits/read"); return bytes }
            check(method == "account/rateLimitResetCredit/consume")
            check(args?["creditId"] == "early" && UUID(uuidString: args?["idempotencyKey"] ?? "") != nil)
            if outcome == "timeout" { throw ClientError.timeout }
            return Data("{\"outcome\":\"\(outcome)\"}".utf8)
        }
        check(calls == 2 && result == expected)
        check(request.apply { _, _ in fatalError() } == .failed)
    }

    let suite = "CodexWeekTests." + UUID().uuidString
    let store = UserDefaults(suiteName: suite)!
    defer { store.removePersistentDomain(forName: suite) }
    let menu = Menu(testing: true)
    menu.data = s
    menu.paint()
    func click(_ key: String) {
        guard let action = menu.actions[key], action.isEnabled else { fatalError("Missing: \(key)") }
        action.runAction()
    }
    func validate() {
        let view = menu.content.view
        for child in view.subviews { check(view.bounds.contains(child.frame)) }
        for a in menu.actions.values { check(a.superview?.bounds.contains(a.frame) == true) }
    }
    let full = menu.content.view.frame.height
    check(menu.item.button?.title.trimmingCharacters(in: .whitespaces) == "8% / 68%")
    let gear = menu.actions["settings"]!
    check(gear.frame.width == gear.frame.height && gear.frame.minX > menu.actions["startup"]!.frame.maxX)
    click("settings"); click("compact"); click("week"); click("credits"); click("divider")
    validate()
    menu.options.save(store)
    check(Options.load(store) == menu.options)
    click("done")
    check(menu.item.button?.title.contains("8% / 47,5 кр.") == true)
    check(menu.content.view.frame.height < full && !menu.content.view.subviews.contains { $0 is NSBox })
    for mask in 0..<32 {
        menu.options = Options(five: mask&1 != 0, week: mask&2 != 0, credits: mask&4 != 0, divider: mask&8 != 0, compact: mask&16 != 0)
        menu.paint()
        validate()
        check(menu.item.button?.title.trimmingCharacters(in: .whitespaces) == s.components(menu.options).map { $0.0 }.joined(separator: " / "))
        check(menu.content.view.subviews.contains { $0 is NSBox } == menu.options.divider)
        check(menu.actions["reset"]?.isEnabled == true)
    }
    menu.options = Options()
    menu.confirming = true
    menu.paint()
    validate()
    click("cancel")
    check(!menu.confirming)
    menu.busy = true
    menu.paint()
    check(menu.actions["refresh"]?.isEnabled == false && menu.actions["reset"]?.isEnabled == false)
    menu.busy = false
    menu.data = nil
    menu.paint()
    check(menu.item.button?.title == "" && menu.actions["reset"]?.isEnabled == false)
    menu.data = s
    menu.paint()
    // macOS 26 attaches menu bar items and presents popovers asynchronously.
    func waitFor(_ what: String, _ ready: () -> Bool) {
        let deadline = Date().addingTimeInterval(4)
        repeat {
            RunLoop.main.run(until: Date().addingTimeInterval(0.04))
            if ready() { break }
        } while Date() < deadline
        check(ready(), what)
    }
    waitFor("status button window") { menu.item.button?.window != nil }
    for pass in 0..<10 {
        menu.toggle()
        waitFor("open popover") { menu.pop.isShown }
        if pass == 0 { try capture("Menu") }
        click("settings"); validate()
        if pass == 0 { try capture("Settings") }
        click("done")
        menu.toggle()
        waitFor("dismiss popover") { !menu.pop.isShown }
    }
    func capture(_ name: String) throws {
        let view = menu.content.view
        view.wantsLayer = true
        view.effectiveAppearance.performAsCurrentDrawingAppearance {
            view.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor
        }
        view.layoutSubtreeIfNeeded()
        guard let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { fatalError("Missing surface") }
        view.cacheDisplay(in: view.bounds, to: bitmap)
        let png = bitmap.representation(using: .png, properties: [:])!
        try png.write(to: URL(fileURLWithPath: "build/" + name + ".png"))
    }
    let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("codex-week-" + UUID().uuidString)
    defer { try? FileManager.default.removeItem(at: tmp) }
    func stub(_ body: String) throws {
        try ("#!/bin/sh\n" + body).write(to: tmp, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: tmp.path)
    }
    try stub("""
    test "$1 $2" = "app-server --stdio" || exit 2
    read -r init
    echo '{"id":1,"result":{}}'
    read -r inited
    read -r req
    case "$req" in *excludeResetCreditDetails*) ;; *) exit 3;; esac
    echo 'noise'
    echo '{"method":"event"}'
    echo '{"id":99,"result":{}}'
    echo '{"id":2,"result":\(sample)}'
    """)
    let reply = try Client(executable: tmp).read(details: false)
    check(reply.balance == s.balance && reply.week == s.week)
    for text in ["exit 2", "echo '{\"id\":1,\"error\":{}}'", "exec sleep 2"] {
        try stub(text)
        check((try? Client(executable: tmp, timeout: 0.3)) == nil)
    }
    print("\(total) macOS checks passed, including menu, settings, reset simulation and CLI transport.")
}
