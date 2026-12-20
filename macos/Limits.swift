import Foundation

struct Options: Codable, Equatable {
    var five = true, week = true, credits = false, compact = false, activity = false

    // Older preferences have no activity flag. Their obsolete separator flag is ignored.
    init(five: Bool = true, week: Bool = true, credits: Bool = false, compact: Bool = false, activity: Bool = false) {
        self.five = five; self.week = week; self.credits = credits
        self.compact = compact; self.activity = activity
    }
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        five = try c.decodeIfPresent(Bool.self, forKey: .five) ?? true
        week = try c.decodeIfPresent(Bool.self, forKey: .week) ?? true
        credits = try c.decodeIfPresent(Bool.self, forKey: .credits) ?? false
        compact = try c.decodeIfPresent(Bool.self, forKey: .compact) ?? false
        activity = try c.decodeIfPresent(Bool.self, forKey: .activity) ?? false
    }

    static func load(_ defaults: UserDefaults = .standard) -> Options {
        guard let data = defaults.data(forKey: "appearance"),
              let options = try? JSONDecoder().decode(Self.self, from: data) else { return Options() }
        return options
    }

    func save(_ defaults: UserDefaults = .standard) {
        defaults.set(try? JSONEncoder().encode(self), forKey: "appearance")
    }
}

struct Window: Equatable {
    let remaining: Int
    let reset: Date?
}

struct Reading: Decodable {
    struct Bucket: Decodable {
        let usedPercent: Double?
        let windowDurationMins: Int?
        let resetsAt: Double?
    }
    struct Credits: Decodable {
        let balance: String?
        let unlimited: Bool?
        var display: String? {
            if unlimited == true { return "∞" }
            guard let raw = balance, raw.range(of: #"^[0-9]{1,14}(\.[0-9]{1,12})?$"#, options: .regularExpression) != nil,
                  let amount = Decimal(string: raw, locale: Locale(identifier: "en_US_POSIX")) else { return nil }
            if amount > 0 && amount < 0.01 { return "<0,01" }
            let format = NumberFormatter()
            format.locale = Locale(identifier: "ru_RU")
            format.numberStyle = .decimal
            format.usesGroupingSeparator = false
            format.maximumFractionDigits = 2
            return format.string(from: NSDecimalNumber(decimal: amount))
        }
    }
    struct Limits: Decodable {
        let limitId: String?
        let primary, secondary: Bucket?
        let credits: Credits?
    }
    struct Ticket: Decodable {
        let id, status, resetType: String?
        let expiresAt: Double?
    }
    struct Inventory: Decodable {
        let availableCount: Int?
        let credits: [Ticket]?
    }
    let accountId: String?
    let rateLimits: Limits?
    let rateLimitsByLimitId: [String: Limits?]?
    let rateLimitResetCredits: Inventory?
}

struct Snapshot {
    var five, week: Window?
    var balance, account, ticket: String?
    var expires: Date?
    var count: Int?
    var details = false
    var checked: Date

    init(_ data: Data, now: Date = Date()) throws {
        let read = try JSONDecoder().decode(Reading.self, from: data)
        checked = now
        let primary = read.rateLimitsByLimitId?["codex"] ?? nil
        guard let limits = primary ?? read.rateLimits, [nil, "", "codex"].contains(limits.limitId) else { return }
        balance = limits.credits?.display
        for bucket in [limits.primary, limits.secondary].compactMap({ $0 }) {
            guard let percent = bucket.usedPercent else { continue }
            let reset = bucket.resetsAt.flatMap { $0 > 0 && $0 < 253402300800 ? Date(timeIntervalSince1970: $0) : nil }
            if let reset, reset <= now { continue }
            let window = Window(remaining: Int(max(0, min(100, 100 - percent)).rounded()), reset: reset)
            if bucket.windowDurationMins == 300 && five == nil { five = window }
            if bucket.windowDurationMins == 10080 && week == nil { week = window }
        }
        account = read.accountId.flatMap { $0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? nil : $0 }
        let inventory = read.rateLimitResetCredits
        count = inventory?.availableCount.flatMap { $0 >= 0 ? $0 : nil }
        details = inventory?.credits != nil
        for row in inventory?.credits ?? [] where row.status == "available" && row.resetType == "codexRateLimits" {
            guard let id = row.id, !id.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { continue }
            let expiration = row.expiresAt.map { Date(timeIntervalSince1970: $0) }
            guard (expiration ?? .distantFuture) > now, (row.expiresAt ?? 0) < 253402300800 else { continue }
            if ticket == nil || (expiration ?? .distantFuture) < (expires ?? .distantFuture) {
                ticket = id
                expires = expiration
            }
        }
    }

    var hasData: Bool { five != nil || week != nil || balance != nil }
    var canReset: Bool {
        (count ?? 0) > 0 && (ticket != nil || (!details && account != nil)) &&
        ((five?.remaining ?? 100) < 100 || (week?.remaining ?? 100) < 100)
    }

    func components(_ options: Options) -> [(String, Bool)] {
        var parts = [(String, Bool)]()
        if options.five, let five { parts.append(("\(five.remaining)%", five.remaining <= 20)) }
        if options.week, let week { parts.append(("\(week.remaining)%", week.remaining <= 20)) }
        if options.credits, let balance { parts.append(("\(balance) кр.", false)) }
        return parts
    }

    func valid(until now: Date) -> Bool {
        (-1..<900).contains(now.timeIntervalSince(checked)) &&
        [five?.reset, week?.reset, expires].compactMap { $0 }.allSatisfy { $0 > now }
    }

    func cached(_ now: Date) -> Snapshot? {
        guard (-1..<900).contains(now.timeIntervalSince(checked)) else { return nil }
        var copy = self
        if let reset = five?.reset, reset <= now { copy.five = nil }
        if let reset = week?.reset, reset <= now { copy.week = nil }
        copy.count = nil
        copy.ticket = nil
        copy.expires = nil
        copy.account = nil
        return copy.hasData ? copy : nil
    }
}

enum ResultMessage: String {
    case success = "Лимиты сброшены."
    case changed = "Данные изменились. Сброс отменён."
    case empty = "Нет доступных сбросов."
    case nothing = "Нет лимитов для сброса."
    case unknown = "Сброс не подтверждён. Проверьте остаток."
    case failed = "Сброс не отправлен."
}

final class Attempt {
    let approved: Snapshot
    private let lock = NSLock()
    private var started = false
    init(_ snapshot: Snapshot) { approved = snapshot }

    func apply(now: Date = Date(), call: (String, [String: String]?) throws -> Data) -> ResultMessage {
        lock.lock()
        defer { lock.unlock() }
        guard !started, approved.valid(until: now), approved.canReset else { return .failed }
        started = true
        guard let fresh = try? Snapshot(call("account/rateLimits/read", nil), now: now) else { return .failed }
        if fresh.count == 0 { return .empty }
        func matches(_ before: Window?, _ after: Window?) -> Bool {
            guard let before, let after else { return before == after }
            return before.reset == after.reset && before.remaining >= after.remaining
        }
        guard fresh.canReset, fresh.account == approved.account, fresh.ticket == approved.ticket,
              fresh.count == approved.count, matches(approved.five, fresh.five), matches(approved.week, fresh.week)
        else { return .changed }
        var args = ["idempotencyKey": UUID().uuidString]
        args["creditId"] = fresh.ticket
        guard let reply = try? call("account/rateLimitResetCredit/consume", args),
              let obj = try? JSONSerialization.jsonObject(with: reply) as? [String: Any] else { return .unknown }
        switch obj["outcome"] as? String {
        case "reset", "alreadyRedeemed": return .success
        case "noCredit": return .empty
        case "nothingToReset": return .nothing
        default: return .unknown
        }
    }
}
