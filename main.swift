import AppKit

let app = NSApplication.shared
app.setActivationPolicy(.accessory)

let alert = NSAlert()
alert.messageText = "Hello"
alert.informativeText = "hello world!"
alert.alertStyle = .informational
alert.addButton(withTitle: "OK")

app.activate(ignoringOtherApps: true)
alert.runModal()
