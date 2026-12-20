import Foundation
import CryptoKit
import Darwin

// Keep calendar days from the account unchanged. Map local event times to the
// same civil calendar, including both occurrences of an hour when DST ends.
enum Clock {
    static let calendar: Calendar = {
        var c = Calendar(identifier: .gregorian)
        c.timeZone = TimeZone(secondsFromGMT: 0)!
        return c
    }()
    static func local(_ t: Date) -> Date {
        t.addingTimeInterval(Double(TimeZone.current.secondsFromGMT(for: t)))
    }
    static func date(_ t: Date, _ format: String) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "ru_RU")
        f.calendar = calendar
        f.timeZone = calendar.timeZone
        f.dateFormat = format
        return f.string(from: t)
    }
    static func floor(_ t: Date, _ mode: Int) -> Date {
        if mode == 2 {
            let day = calendar.startOfDay(for: t)
            return day.addingTimeInterval(-86400 * Double((calendar.component(.weekday, from: t) + 5) % 7))
        }
        let component: Calendar.Component = [.hour, .day, .day, .month, .year][mode]
        return calendar.dateInterval(of: component, for: t)!.start
    }
    static func step(_ t: Date, _ mode: Int, _ n: Int) -> Date {
        let unit: Calendar.Component = [.hour, .day, .weekOfYear, .month, .year][mode]
        return calendar.date(byAdding: unit, value: n, to: t)!
    }
}

struct Usage {
    var account: Int64?
    var local: Int64 = 0, input: Int64 = 0, cached: Int64 = 0, output: Int64 = 0, reasoning: Int64 = 0
    var calls = 0
    var millis: Int64 = 0
    var five: Double?, week: Double?
    var reset: Date?
    var confirmed = false
    var localOnly: Int64 = 0
    var tokens: Int64? { account.map { $0 + localOnly } ?? (calls == 0 ? nil : local) }
    var duration: String {
        let t = millis / 1000
        return String(format: "%02lld:%02lld:%02lld", t/3600, t/60%60, t%60)
    }
    static func decimal(_ x: Double) -> String {
        let value = String(format: "%.2f", x).replacingOccurrences(of: ".", with: ",")
        return value.replacingOccurrences(of: ",?0{1,2}$", with: "", options: .regularExpression)
    }
    var limits: String {
        [five.map { "5 ч ≈ \(Self.decimal($0)) %" },
         week.map { "Неделя ≈ \(Self.decimal($0)) %" }].compactMap { $0 }.joined(separator: "    ")
    }
    mutating func mark(_ t: Date, _ exact: Bool) {
        if reset == nil || (exact && !confirmed) || (confirmed == exact && t < reset!) { reset = t; confirmed = exact }
    }
    mutating func add(_ u: Usage) {
        if let n = u.account { account = (account ?? 0) + n }
        local += u.local; input += u.input; cached += u.cached; output += u.output
        reasoning += u.reasoning; calls += u.calls; millis += u.millis
        if let n = u.five { five = (five ?? 0) + n }
        if let n = u.week { week = (week ?? 0) + n }
        if let date = u.reset { mark(date, u.confirmed) }
    }
}

struct UsageBook {
    var days = [Date:Int64]()
    var hours = [Date:Usage]()
    var partial = false
    var empty: Bool { days.isEmpty && hours.isEmpty }
    mutating func profile(_ data: Data) {
        struct Reply: Decodable {
            struct Day: Decodable { let startDate: String; let tokens: Int64 }
            let dailyUsageBuckets: [Day]?
        }
        guard let rows = try? JSONDecoder().decode(Reply.self, from: data).dailyUsageBuckets else {
            partial = true; return
        }
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.timeZone = Clock.calendar.timeZone
        format.dateFormat = "yyyy-MM-dd"
        for row in rows where (0...1_000_000_000_000_000).contains(row.tokens) {
            if let date = format.date(from: row.startDate) { days[date] = row.tokens }
        }
    }
    func sum(_ start: Date, _ end: Date, _ hourly: Bool) -> Usage {
        if hourly && end.timeIntervalSince(start) == 3600 { return hours[start] ?? Usage() }
        var s = Usage()
        for (t,u) in hours where t >= start && t < end {
            s.add(u)
            if !hourly && days[Clock.floor(t,1)] == nil { s.localOnly += u.local }
        }
        if !hourly {
            for (day,n) in days where day >= start && day < end { s.account = (s.account ?? 0) + n }
        }
        return s
    }
    static func markKey(_ account: String) -> String {
        "resets." + SHA256.hash(data: Data(account.utf8)).map { String(format: "%02x", $0) }.joined()
    }
    static func record(_ account: String) {
        let key = markKey(account)
        var items = UserDefaults.standard.array(forKey: key) as? [Double] ?? []
        items.append(Date().timeIntervalSince1970)
        UserDefaults.standard.set(items, forKey: key)
    }
    mutating func restore(_ account: String) {
        let values = UserDefaults.standard.array(forKey: Self.markKey(account)) as? [Double] ?? []
        for t in values where t > 0 && t < 4102444800 {
            let date = Clock.local(Date(timeIntervalSince1970: t))
            hours[Clock.floor(date,0), default: Usage()].mark(date,true)
        }
    }
}

final class ActivityReader {
    struct Sample {
        let at, reset, used: Double
        let minutes: Int
    }
    struct Span { let start, end: Int64 }
    private final class Log {
        var session = ""
        var offset: UInt64 = 0, size: UInt64 = 0
        var write: Date?
        var since: Int64 = 0, total: Int64 = 0
        var starts = [String:Int64]()
        var hours = [Date:Usage]()
        var spans = [Span]()
        var samples = [Sample]()
    }
    private var cache = [URL:Log]()
    private var owner = ""
    private let iso: ISO8601DateFormatter = {
        let fmt = ISO8601DateFormatter()
        fmt.formatOptions = [.withInternetDateTime,.withFractionalSeconds]
        return fmt
    }()
    private let seconds = ISO8601DateFormatter()
    private typealias Object = [String:Any]

    private func parse(_ line: Data, _ log: Log) {
        let prefix = String(decoding: line.prefix(log.offset == 0 ? 2048 : 512), as: UTF8.self)
        func field(_ key: String, _ text: String) -> String? {
            guard let start = text.range(of: "\"\(key)\":\"")?.upperBound,
                  let end = text[start...].firstIndex(of: "\"") else { return nil }
            return String(text[start..<end])
        }
        guard let time = field("timestamp",prefix),
              let date = iso.date(from: time) ?? seconds.date(from: time) else { return }
        let ms = Int64((date.timeIntervalSince1970 * 1000).rounded())
        if log.offset == 0 {
            guard prefix.contains("\"type\":\"session_meta\""), field("creator_account_id",prefix) == owner,
                  let id = field("id",prefix) else { return }
            log.session = id; log.since = ms
            return
        }
        guard ms >= log.since, (946684800000...4133980800000).contains(ms),
              prefix.contains("\"type\":\"event_msg\""), let location = prefix.range(of: "\"payload\":{") else { return }
        let payload = String(prefix[location.upperBound...])
        guard let kind = field("type",payload) else { return }
        if kind != "token_count" {
            guard let turn = field("turn_id",payload) else { return }
            if kind == "task_started" { log.starts[turn] = ms }
            if (kind == "task_complete" || kind == "turn_aborted"),
               let start = log.starts.removeValue(forKey: turn), start < ms {
                log.spans.append(Span(start: start, end: ms))
            }
            return
        }
        guard let obj = try? JSONSerialization.jsonObject(with: line) as? Object,
              let event = obj["payload"] as? Object else { return }
        if let limits = event["rate_limits"] as? Object, [nil,"","codex"].contains(limits["limit_id"] as? String) {
            for key in ["primary","secondary"] {
                guard let window = limits[key] as? Object, let used = window["used_percent"] as? Double,
                      let reset = window["resets_at"] as? Double, reset > date.timeIntervalSince1970,
                      let minutes = window["window_minutes"] as? Int, [300,10080].contains(minutes),
                      (0...100).contains(used) else { continue }
                log.samples.append(Sample(at: date.timeIntervalSince1970, reset: reset, used: used, minutes: minutes))
            }
        }
        guard let info = event["info"] as? Object, let usage = info["total_token_usage"] as? Object else { return }
        func count(_ obj: Object, _ key: String) -> Int64 {
            guard let n = obj[key] as? Int64, (0...1_000_000_000_000_000).contains(n) else { return 0 }
            return n
        }
        let total = count(usage,"total_tokens")
        guard total > log.total else { return }
        let delta = total - log.total
        log.total = total
        let last = info["last_token_usage"] as? Object ?? [:]
        let n = count(last,"total_tokens")
        let h = Clock.floor(Clock.local(date),0)
        var u = log.hours[h] ?? Usage()
        u.local += n > 0 ? n : delta; u.calls += 1
        u.input += count(last,"input_tokens"); u.cached += count(last,"cached_input_tokens")
        u.output += count(last,"output_tokens"); u.reasoning += count(last,"reasoning_output_tokens")
        log.hours[h] = u
    }

    private func load(_ file: URL, cancelled: () -> Bool) throws -> Log {
        let attr = try file.resourceValues(forKeys: [.fileSizeKey,.contentModificationDateKey])
        let size = UInt64(attr.fileSize ?? 0)
        var log = cache[file] ?? Log()
        if size < log.size || (size == log.size && attr.contentModificationDate != log.write) { log = Log() }
        cache[file] = log
        if size == log.size && attr.contentModificationDate == log.write { return log }
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        try handle.seek(toOffset: log.offset)
        var start = log.offset, line = Data()
        let newline = Data([10])
        let event = Data("\"type\":\"event_msg\"".utf8)
        while start < size {
            if cancelled() { throw CancellationError() }
            guard let block = try handle.read(upToCount: Int(min(262144,size-start))), !block.isEmpty else { break }
            var i = 0
            while i < block.count {
                let found = block.range(of: newline, in: i..<block.count)
                let end = found?.lowerBound ?? block.count
                line.append(block[i..<min(end,i+65536-line.count)])
                guard found != nil else { break }
                if log.offset == 0 || line.prefix(160).range(of: event) != nil {
                    autoreleasepool { parse(line,log) }
                }
                line.removeAll(keepingCapacity: true)
                if log.session.isEmpty { return log }
                i = end+1; log.offset = start+UInt64(i)
            }
            start += UInt64(block.count)
        }
        log.size = size; log.write = attr.contentModificationDate
        return log
    }
    func read(home: URL, account: String, profile: UsageBook, cancelled: () -> Bool = { false }) throws -> UsageBook {
        guard !account.isEmpty else { return profile }
        if owner != account { cache.removeAll(); owner = account }
        var result = profile
        var spans = [Span](), samples = [Sample](), seen = Set<String>(), paths = Set<URL>()
        for dir in ["sessions","archived_sessions"] {
            let root = home.appendingPathComponent(dir)
            guard (try? root.resourceValues(forKeys:[.isSymbolicLinkKey]).isSymbolicLink) == false,
                  let walker = FileManager.default.enumerator(at: root, includingPropertiesForKeys: [.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey,.contentModificationDateKey], options: [.skipsHiddenFiles]) else { continue }
            for case let file as URL in walker {
                if cancelled() { throw CancellationError() }
                guard file.pathExtension == "jsonl", file.lastPathComponent.hasPrefix("rollout-") else { continue }
                let attr = try? file.resourceValues(forKeys: [.isRegularFileKey,.isSymbolicLinkKey])
                guard attr?.isRegularFile == true, attr?.isSymbolicLink != true else { continue }
                paths.insert(file)
                do {
                    let log = try load(file,cancelled: cancelled)
                    guard !log.session.isEmpty, seen.insert(log.session).inserted else { continue }
                    for (t,u) in log.hours { result.hours[t,default: Usage()].add(u) }
                    spans += log.spans; samples += log.samples
                } catch is CancellationError { throw CancellationError() }
                catch { result.partial = true }
            }
        }
        cache = cache.filter { paths.contains($0.key) }
        Self.merge(&result,spans,samples)
        return result
    }

    static func merge(_ book: inout UsageBook, _ spans: [Span], _ readings: [Sample]) {
        var through: Int64 = 0
        for span in spans.sorted(by: { $0.start < $1.start }) {
            var t = max(through,span.start)
            while t < span.end {
                let local = Clock.local(Date(timeIntervalSince1970: Double(t)/1000))
                let hour = Clock.floor(local,0)
                let next = min(span.end,t+max(1,3600000-Int64((local.timeIntervalSince(hour)*1000).rounded())))
                book.hours[hour, default: Usage()].millis += next-t
                t = next
            }
            through = max(t,through)
        }
        let samples = readings.sorted { $0.at < $1.at }
        for minutes in [300,10080] {
            var reset = 0.0, previous = 0.0, high = 0.0
            for sample in samples where sample.minutes == minutes {
                if sample.reset < reset && sample.used >= high { continue }
                let scheduled = reset > 0 && reset <= sample.at && sample.reset != reset
                let drop = previous > 0 && (sample.used+1.5 < high || (sample.used == 0 && high > 0))
                if scheduled || drop {
                    let date = Clock.local(Date(timeIntervalSince1970: scheduled ? reset : sample.at))
                    book.hours[Clock.floor(date,0),default: Usage()].mark(date,false)
                }
                if drop && !scheduled { reset = sample.reset; high = 0 }
                if sample.reset != reset {
                    let witnessed = scheduled && sample.reset - Double(minutes*60) >= previous-1
                    reset = sample.reset; high = witnessed ? 0 : sample.used; previous = sample.at
                    if !witnessed { continue }
                }
                previous = sample.at
                if sample.used < high { continue }
                let change = sample.used-high
                high = sample.used
                let h = Clock.floor(Clock.local(Date(timeIntervalSince1970: sample.at)),0)
                var u = book.hours[h] ?? Usage()
                if minutes == 300 { u.five = (u.five ?? 0) + change }
                else { u.week = (u.week ?? 0) + change }
                book.hours[h] = u
            }
        }
    }
}
