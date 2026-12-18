import AppKit

let app = NSApplication.shared
app.setActivationPolicy(.accessory)

let alert = NSAlert()
alert.messageText = "Hello"
alert.informativeText = "hello world! 😄"
alert.alertStyle = .informational
if let iconPath = Bundle.main.path(forResource: "AppIcon", ofType: "icns")
    ?? (FileManager.default.fileExists(atPath: "AppIcon.png") ? "AppIcon.png" : nil),
   let icon = NSImage(contentsOfFile: iconPath) {
    alert.icon = icon
}
alert.addButton(withTitle: "OK")

app.activate(ignoringOtherApps: true)
alert.runModal()
