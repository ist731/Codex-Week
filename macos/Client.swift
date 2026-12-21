import Foundation
import Darwin

enum ClientError: Error { case missing, timeout, invalid }

final class Client {
    private let process = Process()
    private let input = Pipe(), output = Pipe()
    private var buffer = Data()
    private var sequence = 0
    private let timeout: TimeInterval

    static func locate() throws -> URL {
        let home = FileManager.default.homeDirectoryForCurrentUser
        let paths = ["\(home.path)/.local/bin", "\(home.path)/.npm-global/bin", "\(home.path)/.volta/bin",
                     "/opt/homebrew/bin", "/usr/local/bin", "/Applications/Codex.app/Contents/Resources",
                     "\(home.path)/Applications/Codex.app/Contents/Resources"]
        let system = (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init)
        let nvm = home.appendingPathComponent(".nvm/versions/node")
        let versions = (try? FileManager.default.contentsOfDirectory(atPath: nvm.path)) ?? []
        // Respect the same absolute PATH entries as the shell, then look in
        // typical install locations when launched from Finder or at login.
        for dir in system + paths + versions.sorted(by: { $0.localizedStandardCompare($1) == .orderedDescending })
            .map({ nvm.appendingPathComponent($0 + "/bin").path }) where dir.hasPrefix("/") {
            let url = URL(fileURLWithPath: dir).appendingPathComponent("codex")
            if FileManager.default.isExecutableFile(atPath: url.path) { return url }
        }
        throw ClientError.missing
    }

    init(executable: URL? = nil, timeout: TimeInterval = 18) throws {
        self.timeout = timeout
        let url = try executable ?? Self.locate()
        process.executableURL = url
        process.arguments = ["app-server", "--stdio"]
        process.currentDirectoryURL = FileManager.default.homeDirectoryForCurrentUser
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = url.deletingLastPathComponent().path + ":/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        process.environment = env
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        try process.run()
        do {
            let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.7.7"
            _ = try rpc("initialize", ["clientInfo": ["name": "codex_week", "title": "Codex Week", "version": version]])
            try send(["method": "initialized", "params": [String: String]()])
        } catch { stop(); throw error }
    }

    private func stop() {
        try? input.fileHandleForWriting.close()
        if process.isRunning { process.terminate() }
        try? output.fileHandleForReading.close()
    }

    deinit { stop() }

    private func send(_ body: [String: Any]) throws {
        var data = try JSONSerialization.data(withJSONObject: body)
        data.append(10)
        try input.fileHandleForWriting.write(contentsOf: data)
    }

    private func line(_ deadline: TimeInterval) throws -> Data {
        while ProcessInfo.processInfo.systemUptime < deadline {
            if let end = buffer.firstIndex(of: 10) {
                let data = Data(buffer[..<end])
                buffer.removeSubrange(...end)
                return data
            }
            guard buffer.count < 4_194_304 else { throw ClientError.invalid }
            let fd = output.fileHandleForReading.fileDescriptor
            var item = pollfd(fd: fd, events: Int16(POLLIN), revents: 0)
            let ready = poll(&item, 1, 100)
            if ready == 0 || (ready < 0 && errno == EINTR) { continue }
            guard ready > 0 else { throw ClientError.invalid }
            var bytes = [UInt8](repeating: 0, count: 8192)
            let n = Darwin.read(fd, &bytes, 8192)
            if n < 0 && errno == EINTR { continue }
            guard n > 0 else { throw ClientError.invalid }
            buffer.append(contentsOf: bytes.prefix(n))
        }
        throw ClientError.timeout
    }

    private func rpc(_ method: String, _ args: [String: Any]?) throws -> Data {
        sequence += 1
        var payload: [String: Any] = ["method": method, "id": sequence]
        payload["params"] = args
        try send(payload)
        let deadline = ProcessInfo.processInfo.systemUptime + timeout
        while true {
            let data = try line(deadline)
            guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  obj["method"] == nil, obj["id"] as? Int == sequence else { continue }
            guard obj["error"] == nil, let result = obj["result"] as? [String: Any] else { throw ClientError.invalid }
            return try JSONSerialization.data(withJSONObject: result)
        }
    }

    func read(details: Bool) throws -> Snapshot {
        try Snapshot(rpc("account/rateLimits/read", details ? nil : ["excludeResetCreditDetails": true]))
    }

    func profile(for account: String) throws -> UsageBook {
        guard try read(details: false).account == account else { throw ClientError.invalid }
        var book = UsageBook()
        if let result = try? rpc("account/usage/read", [:]) { book.profile(result) }
        else { book.partial = true }
        return book
    }

    func redeem(_ attempt: Attempt) -> ResultMessage {
        attempt.apply { try self.rpc($0, $1) }
    }
}
