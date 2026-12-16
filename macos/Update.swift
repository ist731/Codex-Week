import Foundation
import Security
import CryptoKit
import Darwin

enum UpdateError: Error { case invalid, install }

struct Release {
    static let base = "https://github.com/ist731/Codex-Week/releases/"
    static let archive = "CodexWeek-macOS-universal.zip"
    let version: String
    let digest: String
    var path: String { "download/v\(version)/\(Self.archive)" }

    static func parse(_ body: Data, current: String, certificate: Data) throws -> Release? {
        guard body.count < 4096, let text = String(data: body, encoding: .ascii) else { throw UpdateError.invalid }
        let lines = text.components(separatedBy: "\n")
        let prefix = "# Codex Week v", marker = "# signature "
        guard lines.count == 5, lines[4].isEmpty, lines[0].hasPrefix(prefix), lines[3].hasPrefix(marker),
              let signature = Data(base64Encoded: String(lines[3].dropFirst(marker.count))),
              let cert = SecCertificateCreateWithData(nil, certificate as CFData),
              let key = SecCertificateCopyKey(cert) else { throw UpdateError.invalid }
        let payload = Data((lines.prefix(3).joined(separator: "\n") + "\n").utf8)
        guard SecKeyVerifySignature(key, .rsaSignatureMessagePKCS1v15SHA256, payload as CFData, signature as CFData, nil)
        else { throw UpdateError.invalid }
        let version = String(lines[0].dropFirst(prefix.count))
        func parts(_ value: String) throws -> [Int] {
            let pieces = value.components(separatedBy: ".")
            let numbers = pieces.compactMap { Int($0) }
            guard numbers.count == 3, numbers.allSatisfy({ (0...65535).contains($0) }),
                  numbers.map({ String($0) }).joined(separator: ".") == value else { throw UpdateError.invalid }
            return numbers
        }
        let hash = String(lines[2].prefix(64))
        guard hash.count == 64, hash.allSatisfy({ $0.isHexDigit }), lines[2] == hash + "  " + archive else {
            throw UpdateError.invalid
        }
        guard try parts(current).lexicographicallyPrecedes(parts(version)) else { return nil }
        return Release(version: version, digest: hash)
    }

    func verify(_ data: Data) throws {
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard hash == digest else { throw UpdateError.invalid }
    }
}

final class StagedUpdate {
    let folder: URL
    let version: String
    var candidate: URL { folder.appendingPathComponent("Codex Week.app") }
    private var cleanup = true

    init(folder: URL, version: String) { self.folder = folder; self.version = version }
    deinit { if cleanup { try? FileManager.default.removeItem(at: folder) } }

    // Swap only the running bundle with a verified release on the same volume.
    // If launching fails, put the original bundle back before removing staging.
    func install(over target: URL, launch: (URL) throws -> Void) throws {
        guard renamex_np(target.path, candidate.path, UInt32(RENAME_SWAP)) == 0 else { throw UpdateError.install }
        do { try launch(target) }
        catch {
            if renamex_np(target.path, candidate.path, UInt32(RENAME_SWAP)) != 0 { cleanup = false }
            throw UpdateError.install
        }
    }

    static func request(_ path: String, maximum: Int) async throws -> Data {
        guard let url = URL(string: Release.base + path) else { throw UpdateError.invalid }
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForResource = 90
        config.timeoutIntervalForRequest = 25
        config.httpShouldSetCookies = false
        let session = URLSession(configuration: config)
        defer { session.invalidateAndCancel() }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData)
        request.setValue("CodexWeek", forHTTPHeaderField: "User-Agent")
        let (file, response) = try await session.download(for: request)
        defer { try? FileManager.default.removeItem(at: file) }
        guard (response as? HTTPURLResponse)?.statusCode == 200,
              response.url?.scheme == "https", let host = response.url?.host,
              host == "github.com" || host.hasSuffix(".githubusercontent.com"),
              let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize,
              (1...maximum).contains(size) else { throw UpdateError.invalid }
        return try Data(contentsOf: file)
    }

    static func check() async throws -> StagedUpdate? {
        let app = Bundle.main
        guard let current = app.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String,
              let certificate = app.url(forResource: "Update", withExtension: "cer") else { return nil }
        let manifest = try await request("latest/download/SHA256SUMS.txt", maximum: 4096)
        guard let release = try Release.parse(manifest, current: current, certificate: Data(contentsOf: certificate))
        else { return nil }
        let archive = try await request(release.path, maximum: 32 * 1024 * 1024)
        return try stage(archive, release: release, app: app.bundleURL)
    }

    static func stage(_ archive: Data, release: Release, app: URL) throws -> StagedUpdate {
        try release.verify(archive)
        let dir = try FileManager.default.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: app, create: true)
        let stage = StagedUpdate(folder: dir, version: release.version)
        let zip = dir.appendingPathComponent("release.zip")
        try archive.write(to: zip, options: .withoutOverwriting)
        func run(_ tool: String, _ arguments: [String]) throws {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: tool)
            process.arguments = arguments
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            try process.run()
            process.waitUntilExit()
            guard process.terminationStatus == 0 else { throw UpdateError.invalid }
        }
        try run("/usr/bin/ditto", ["-x", "-k", zip.path, dir.path])
        guard let bundle = Bundle(url: stage.candidate),
              bundle.bundleIdentifier == "io.github.ist731.CodexWeek",
              bundle.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String == release.version,
              bundle.object(forInfoDictionaryKey: "CFBundleExecutable") as? String == "CodexWeek"
        else { throw UpdateError.invalid }
        try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", stage.candidate.path])
        return stage
    }

    static func launch(_ app: URL) throws {
        let process = Process()
        process.executableURL = app.appendingPathComponent("Contents/MacOS/CodexWeek")
        process.arguments = ["--after-update"]
        process.currentDirectoryURL = FileManager.default.homeDirectoryForCurrentUser
        try process.run()
    }
}
