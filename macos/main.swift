import AppKit

signal(SIGPIPE, SIG_IGN)
let app = NSApplication.shared
app.setActivationPolicy(.accessory)
#if TESTING
try runTests()
#else
let menu = Menu()
app.run()
#endif
