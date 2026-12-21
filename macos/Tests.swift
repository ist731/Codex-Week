import AppKit
import CryptoKit

func testPackage() throws {
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent("WeekUpgrade-" + UUID().uuidString)
    let old = root.appendingPathComponent("Codex Week.app")
    try fm.createDirectory(at: old, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: root) }
    let marker = old.appendingPathComponent("original")
    try Data([42]).write(to: marker)
    let bytes = try Data(contentsOf: URL(fileURLWithPath: "build/" + Release.archive))
    let digest = SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined()
    let source = Bundle(url: URL(fileURLWithPath: "build/Codex Week.app"))!
    let version = source.object(forInfoDictionaryKey: "CFBundleShortVersionString") as! String
    let release = Release(version: version, digest: digest)
    precondition((try? release.verify(bytes + Data([1]))) == nil)
    let staged = try StagedUpdate.stage(bytes, release: release, app: old)
    do {
        try staged.install(over: old) { _ in throw UpdateError.install }
        fatalError("Missing rollback")
    } catch { precondition(fm.fileExists(atPath: marker.path)) }
    try staged.install(over: old) { target in
        precondition(fm.isExecutableFile(atPath: target.appendingPathComponent("Contents/MacOS/CodexWeek").path))
        precondition(fm.fileExists(atPath: target.appendingPathComponent("Contents/Resources/Update.cer").path))
    }
    precondition(!fm.fileExists(atPath: marker.path))
    print("Signed app staging, modified archive rejection, installation and rollback passed")
}

func runTests() throws {
    if CommandLine.arguments.contains("--test-package") { try testPackage(); return }
    var total = 0
    func check(_ value: Bool, _ why: String = #function, line: Int = #line) {
        total += 1
        if !value { fatalError("\(why) at \(line)") }
    }
    let manifest = try Data(contentsOf: URL(fileURLWithPath: "../release/test-manifest.txt"))
    try testActivity()
    let cert = try Data(contentsOf: URL(fileURLWithPath: "../release/Update.cer"))
    let newer = try Release.parse(manifest, current: "0.0.0", certificate: cert)
    check(newer?.version == "0.0.1")
    try newer!.verify(Data("b".utf8))
    let same = try Release.parse(manifest, current: "0.0.1", certificate: cert)
    let older = try Release.parse(manifest, current: "1.0.1", certificate: cert)
    check(same == nil && older == nil)
    for i in [0, 14, 33, 144, 233, 568, manifest.count - 2] {
        var tampered = manifest
        tampered[i] ^= 1
        do {
            _ = try Release.parse(tampered, current: "0.0.0", certificate: cert)
            fatalError("Accepted modified manifest")
        } catch { check(true) }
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
        let pixels = view.window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 1
        let line = (view.layer?.borderWidth ?? 0) * pixels * view.frame.width / view.bounds.width
        check(abs(line - 1) < 0.01)
        let dark = view.effectiveAppearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua
        check(abs((view.layer?.borderColor?.alpha ?? 0) - (dark ? 0.08 : 0.04)) < 0.001)
        for child in view.subviews { check(view.bounds.contains(child.frame)) }
        for a in menu.actions.values { check(a.superview?.bounds.contains(a.frame) == true) }
    }
    let full = menu.actions["refresh"]!.frame.height
    let oldOptions = try JSONDecoder().decode(Options.self,from:Data(#"{"five":false,"week":true,"credits":true,"compact":true,"divider":true}"#.utf8))
    check(oldOptions == Options(five:false,week:true,credits:true))
    check(menu.item.button?.title.trimmingCharacters(in: .whitespaces) == "8% / 68%")
    let gear = menu.actions["settings"]!
    check(gear.frame.width == gear.frame.height && gear.frame.minX > menu.actions["startup"]!.frame.maxX)
    click("settings"); check(menu.actions["compact"] == nil); click("week"); click("credits")
    check(menu.actions["divider"] == nil)
    click("activity");check(menu.options.activity);click("activity")
    validate()
    menu.options.save(store)
    check(Options.load(store) == menu.options)
    click("done")
    check(menu.item.button?.title.contains("8% / 47,5 кр.") == true)
    check(menu.actions["refresh"]!.frame.height == full && full == 32 && !menu.content.view.subviews.contains { $0 is NSBox })
    for mask in 0..<16 {
        menu.options = Options(five: mask&1 != 0, week: mask&2 != 0, credits: mask&4 != 0, activity: mask&8 != 0)
        menu.paint()
        validate()
        check(menu.item.button?.title.trimmingCharacters(in: .whitespaces) == s.components(menu.options).map { $0.0 }.joined(separator: " / "))
        check(!menu.content.view.subviews.contains { $0 is NSBox })
        check((menu.activity.superview != nil) == menu.options.activity)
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
    waitFor("status button window") {
        guard let button = menu.item.button, let window = button.window else { return false }
        return button.bounds.width > 0 && window.frame.width > 0
    }
    NSApp.activate(ignoringOtherApps: true)
    // Let the menu bar host finish placing the item before opening a transient popover.
    // Dispatch application activation events even in this command-line test process.
    let deadline = Date().addingTimeInterval(0.75)
    while Date() < deadline {
        if let event = NSApp.nextEvent(matching: .any, until: deadline, inMode: .default, dequeue: true) {
            NSApp.sendEvent(event)
        }
    }
    for pass in 0..<10 {
        menu.toggle()
        waitFor("open popover \(pass + 1)") { menu.pop.isShown }
        if pass == 0 {
            menu.content.view.window?.makeKey()
            let date = Calendar.current.startOfDay(for:Date()).addingTimeInterval(35700)
            var sample = s
            sample.checked = date
            sample.five = Window(remaining: 24, reset: date.addingTimeInterval(3780))
            sample.week = Window(remaining: 71, reset: date.addingTimeInterval(495120))
            menu.data = sample
            menu.paint()
            RunLoop.main.run(until: Date().addingTimeInterval(0.25))
            try capture("Before")
            for dark in [false, true] {
                menu.content.view.appearance = dark ? NSAppearance(named:.darkAqua) : nil
                menu.busy = true
                menu.paint()
                let button = menu.actions["refresh"]!
                let icon = button.subviews.compactMap { $0 as? RefreshGlyph }.first!
                let frame = icon.frame
                check(icon.spinning && button.bounds.contains(frame))
                for degree in 0..<360 {
                    let path = icon.path(at: CGFloat(degree) * .pi / 180)
                    check(icon.bounds.contains(path.bounds.insetBy(dx: -path.lineWidth/2, dy: -path.lineWidth/2)), "Arrow clipped")
                    check(path.bounds.width > 9.5 && path.bounds.height > 9.5, "Incomplete refresh circle")
                }
                RunLoop.main.run(until: Date().addingTimeInterval(0.32))
                check(icon.angle != 0 && icon.frame == frame)
                if !dark { try capture("Updating") }
                menu.busy = false
                menu.paint()
                check(!icon.spinning && icon.angle == 0)
            }
            menu.content.view.appearance = nil
            sample.five = Window(remaining: 8, reset: sample.five?.reset)
            sample.week = Window(remaining: 68, reset: sample.week?.reset)
            sample.checked = date.addingTimeInterval(180)
            menu.data = sample
            menu.paint()
            try capture("Menu")
            var book = UsageBook()
            let today = Clock.floor(Clock.local(Date()),1)
            for i in 0..<90 where i==0 || i*73%11>=3 {
                let d = Clock.step(today,1,-i)
                book.days[d] = 137200+Int64((i*7223987)%34440100)
                var u = Usage()
                let hour = i==0 ? Clock.calendar.component(.hour,from:Clock.local(Date())) : 11
                u.calls = 24;u.local = book.days[d]!;u.week = Double((i+3)%6);u.millis = 2033486
                u.five = Double(7+i%21)
                if hour>0 {
                    var earlier = Usage()
                    earlier.local = u.local/3;u.local -= earlier.local
                    earlier.millis = 2640000;earlier.calls = 11;earlier.five = 5
                    book.hours[Clock.step(d,0,hour-1)] = earlier
                }
                if i==6 || i==13 { u.mark(d.addingTimeInterval(39600),false) }
                book.hours[Clock.step(d,0,hour)] = u
            }
            menu.options.activity = true; menu.options.credits = true
            menu.activity.data(book,""); menu.paint()
            for mode in [0,2,3,1] {
                let tab = menu.activity.tabs[mode]
                check(menu.activity.tabs[1].width < menu.activity.tabs[3].width)
                check(menu.activity.hit(NSPoint(x:tab.minX+1,y:tab.midY)) == 210+mode)
                check(menu.activity.hit(NSPoint(x:tab.maxX-1,y:tab.midY)) == 210+mode)
                menu.activity.activateItem(210+mode)
                validate()
                let columns = menu.activity.page.columns
                let i0 = mode == 1 ? 7 : 0
                let r0 = menu.activity.box(i0)
                let dx = menu.activity.box(i0+(mode == 1 ? 7 : 1)).minX - r0.maxX
                let dy = menu.activity.box(i0+(mode == 1 ? 1 : columns)).minY - r0.maxY
                check(dx == 4 && (mode == 3 || dy == 4) && r0.width == 12)
                check(menu.activity.hit(NSPoint(x:288,y:20)) == 201)
                check(menu.activity.hit(NSPoint(x:27,y:113)) == 203)
                check(menu.activity.hit(NSPoint(x:132,y:menu.activity.foot+17)) == 207)
                if mode == 2 { try capture("Weeks") }
                for i in menu.activity.page.cells.indices {
                    let r = menu.activity.box(i)
                    check(r.width == r.height && menu.activity.bounds.contains(r))
                }
            }
            let (low,high) = menu.activity.range(false)
            check(low == today && Clock.step(today,1,1)==high)
            check(ActivityPage.csv(book,low,high,0).components(separatedBy:"\r\n").count == 27)
            let csv = ActivityPage.csv(book,low,high,1)
            check(csv.components(separatedBy:"\r\n").count == 27 && csv.contains("Итого;;137200;137200"))
            menu.content.view.appearance = NSAppearance(named:.aqua)
            menu.paint()
            validate()
            let colors = menu.activity.activityColors
            check(colors.count == 5)
            for i in 1..<colors.count {
                let c = colors[i]
                check(c.greenComponent > c.redComponent && c.greenComponent > c.blueComponent)
                check(c.greenComponent < colors[i-1].greenComponent)
            }
            try capture("Activity")
            menu.content.view.appearance = NSAppearance(named:.darkAqua)
            menu.paint()
            validate()
            try capture("Dark")
            menu.activity.hot = menu.activity.page.cells.firstIndex(where:{ $0.reset != nil }) ?? 0
            RunLoop.main.run(until: Date().addingTimeInterval(0.55))
            check(menu.activity.showingHint)
            try capture("Hint")
            menu.activity.hot = -1
            check(!menu.activity.showingHint)
            menu.content.view.appearance = nil
            menu.paint()
            let view = menu.activity
            var measured = Usage()
            check(!view.showFive(measured))
            measured.five = 0
            check(view.showFive(measured))
            menu.options.five = false; menu.paint()
            check(!view.showFive(measured) && view.summaryHeight == 112)
            menu.options.five = true; menu.data?.five = nil; menu.paint()
            check(!view.showFive(measured) && view.summaryHeight == 112)
            view.activateItem(207)
            check(view.hit(NSPoint(x:120,y:view.foot+136)) == 206)
            view.activateItem(208)
            try capture("WeeklyOnly")
            menu.data = sample; menu.paint()
            let month = Clock.step(Clock.floor(today,3),3,-2)
            view.activateItem(207)
            check(view.menuOpen && view.hit(NSPoint(x:120,y:view.foot+139)) == 206)
            view.activateItem(206); view.choose(0); view.navigate(-1); view.choose(10)
            let (a,b) = view.range(false)
            check(a == Clock.step(Clock.step(month,3,-3),1,10) && b == Clock.step(month,1,1))
            view.hot = 4
            check(view.range(true) == (a,b))
            view.navigate(0);view.activateItem(207);view.activateItem(202)
            check(view.range(false) == (month,high))
            view.activateItem(207);view.activateItem(208)
            menu.options = Options();menu.paint()
        }
        click("settings"); validate()
        if pass == 0 {
            RunLoop.main.run(until: Date().addingTimeInterval(0.2))
            try capture("Settings")
        }
        click("done")
        menu.toggle()
        waitFor("dismiss popover") { !menu.pop.isShown }
    }
    func capture(_ name: String) throws {
        let view = menu.content.view
        if name == "Settings" {
            print("Capture: active app \(NSApp.isActive), key window \(view.window?.isKeyWindow == true), accent \(NSColor.controlAccentColor)")
        }
        view.wantsLayer = true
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

func testActivity() throws {
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent("WeekHistory-"+UUID().uuidString)
    let sessions = root.appendingPathComponent("sessions")
    try fm.createDirectory(at:sessions,withIntermediateDirectories:true)
    defer { try? fm.removeItem(at:root) }
    let file = sessions.appendingPathComponent("rollout-sample.jsonl")
    let line = #"{"timestamp":"2025-01-03T03:02:16.000Z","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"total_tokens":100},"last_token_usage":{"input_tokens":80,"output_tokens":20,"cached_input_tokens":30,"total_tokens":100}}}}"#
    let data = """
    {"timestamp":"2025-01-03T03:01:00Z","type":"session_meta","payload":{"id":"a","creator_account_id":"test"}}
    {"timestamp":"2025-01-03T03:02:10Z","type":"event_msg","payload":{"type":"task_started","turn_id":"t"}}
    \(line)
    \(line)
    {"timestamp":"2025-01-03T03:02:20Z","type":"event_msg","payload":{"type":"task_complete","turn_id":"t"}}

    """
    try data.write(to:file,atomically:true,encoding:.utf8)
    let reader = ActivityReader()
    let other = try reader.read(home:root,account:"wrong",profile:UsageBook())
    precondition(other.empty)
    for _ in 0..<2 {
        let book = try reader.read(home:root,account:"test",profile:UsageBook())
        let u = book.sum(.distantPast,.distantFuture,true)
        precondition(u.local==100 && u.calls==1 && u.millis==10000 && u.cached==30)
    }
    var u = UsageBook()
    u.profile(Data(#"{"dailyUsageBuckets":[{"startDate":"2025-01-03","tokens":7000000000}]}"#.utf8))
    let start = 1735862400.0
    ActivityReader.merge(&u,[.init(start:1000,end:3200),.init(start:1500,end:4500)],[
        .init(at:start,reset:start+100,used:72,minutes:10080),
        .init(at:start+1,reset:start+100,used:78,minutes:10080),
        .init(at:start+2,reset:start+604802,used:1,minutes:10080)
    ])
    let all = u.sum(.distantPast,.distantFuture,false)
    precondition(all.account==7000000000 && all.millis==3500 && all.week==7 && all.five==nil && all.reset != nil)
    let day = Date(timeIntervalSince1970:start)
    var local = Usage()
    local.calls = 1; local.local = 17
    u.hours[day] = local
    let prior = Clock.step(day,1,-1)
    u.hours[prior] = local
    precondition(u.sum(prior,Clock.step(day,1,1),false).tokens == 7000000017)
    let iso = ActivityPage(u,2,Date(timeIntervalSince1970:1577836800))
    precondition(iso.cells.count == 53)
    var renew = UsageBook()
    ActivityReader.merge(&renew,[],[
        .init(at:start-1,reset:start,used:92,minutes:300),
        .init(at:start+1,reset:start+18000,used:3,minutes:300),
        .init(at:start+2,reset:start+18000,used:7,minutes:300)
    ])
    let five = renew.sum(.distantPast,.distantFuture,false)
    precondition(five.reset != nil && five.five == 7 && five.week == nil)
    print("Activity counters, overlapping turns, reset, duplicates and account isolation passed")
}
