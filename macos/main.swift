import AppKit

signal(SIGPIPE, SIG_IGN)
if CommandLine.arguments.dropFirst().first == "--after-update" {
    let parent = getppid()
    for _ in 0..<100 {
        if parent == 1 || getppid() != parent { break }
        usleep(50_000)
    }
}
let app = NSApplication.shared
app.setActivationPolicy(.accessory)
#if TESTING
_ = Timer.scheduledTimer(withTimeInterval: 0.1, repeats: false) { _ in
    do { try runTests() }
    catch { fatalError("Test failure: \(error)") }
    NSApp.terminate(nil)
}
app.run()
#else
let menu = Menu()
app.run()
#endif
