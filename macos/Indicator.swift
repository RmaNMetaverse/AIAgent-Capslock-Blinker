import AppKit
import CoreGraphics
import Foundation
import ServiceManagement

struct Snapshot: Decodable {
    let active: Int
    let paused: Bool
    let testing: Bool
    let cycle: Int
    let light: Bool?
    let ready: Bool
    let unavailable: Bool
    let agents: [String]
}

final class Indicator: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let smoke = Array(CommandLine.arguments.dropFirst()) == ["--smoke-test"]
    private let product = "AIAgent-CapslockBlinker"
    private let process = Process()
    private let input = Pipe()
    private let output = Pipe()
    private var statusItem: NSStatusItem?
    private let status = NSMenuItem(title: "Starting monitor…", action: nil, keyEquivalent: "")
    private let warning = NSMenuItem(title: "Direct Caps Lock LED unavailable", action: nil, keyEquivalent: "")
    private let connections = NSMenu()
    private let speeds = NSMenu()
    private let pause = NSMenuItem(title: "Pause blinking", action: #selector(togglePause), keyEquivalent: "")
    private let startup = NSMenuItem(title: "Start at login", action: #selector(toggleStartup), keyEquivalent: "")
    private var cycle = 1000
    private var lastLight: Bool?
    private var closing = false
    private var receivedReady = false
    private var signalSources: [DispatchSourceSignal] = []
    private var workerError: String?

    func applicationDidFinishLaunching(_ notification: Notification) {
        let menu = NSMenu()
        menu.delegate = self
        menu.addItem(status)
        menu.addItem(warning)
        warning.isHidden = true
        menu.addItem(.separator())
        pause.target = self
        menu.addItem(pause)
        let speed = NSMenuItem(title: "Blink speed", action: nil, keyEquivalent: "")
        speed.submenu = speeds
        for (title, value) in [("Fast (0.5 s)", 500), ("Normal (1 s)", 1000), ("Slow (2 s)", 2000)] {
            let item = NSMenuItem(title: title, action: #selector(setSpeed(_:)), keyEquivalent: "")
            item.target = self
            item.tag = value
            speeds.addItem(item)
        }
        let custom = NSMenuItem(title: "Custom…", action: #selector(customSpeed), keyEquivalent: "")
        custom.target = self
        speeds.addItem(custom)
        menu.addItem(speed)
        let agents = NSMenuItem(title: "Agent connections", action: nil, keyEquivalent: "")
        agents.submenu = connections
        menu.addItem(agents)
        menu.addItem(withTitle: "Test light", action: #selector(testLight), keyEquivalent: "").target = self
        menu.addItem(withTitle: "Allow keyboard light access", action: #selector(requestAccess), keyEquivalent: "").target = self
        startup.target = self
        menu.addItem(startup)
        menu.addItem(.separator())
        menu.addItem(withTitle: "Quit", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.menu = menu
        item.button?.image = NSImage(systemSymbolName: "capslock", accessibilityDescription: product)
        statusItem = item

        for name in [SIGINT, SIGTERM] {
            signal(name, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: name, queue: .main)
            source.setEventHandler { NSApp.terminate(nil) }
            source.resume()
            signalSources.append(source)
        }
        startWorker()
        if smoke {
            DispatchQueue.main.asyncAfter(deadline: .now() + 15) { NSApp.terminate(nil) }
        }
    }

    private func startWorker() {
        guard let executable = Bundle.main.executableURL else { return }
        process.executableURL = executable.deletingLastPathComponent().appendingPathComponent("capslock-worker")
        process.standardInput = input
        process.standardOutput = output
        process.terminationHandler = { [weak self] _ in
            DispatchQueue.main.async { self?.workerStopped() }
        }
        do {
            try process.run()
        } catch {
            status.title = error.localizedDescription
            if smoke { NSApp.terminate(nil) }
            return
        }
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self = self else { return }
            let file = self.output.fileHandleForReading
            var buffer = Data()
            while true {
                let data = file.availableData
                if data.isEmpty { break }
                buffer.append(data)
                while let newline = buffer.firstIndex(of: 10) {
                    let line = Data(buffer[..<newline])
                    buffer.removeSubrange(...newline)
                    if let state = try? JSONDecoder().decode(Snapshot.self, from: line) {
                        DispatchQueue.main.async { self.refresh(state) }
                    } else if let error = try? JSONDecoder().decode([String: String].self, from: line) {
                        DispatchQueue.main.async {
                            self.workerError = error["error"]
                            self.status.title = self.workerError ?? "Activity monitor stopped"
                        }
                    }
                }
            }
        }
    }

    private func refresh(_ state: Snapshot) {
        guard !closing else { return }
        if state.light != lastLight {
            if let light = state.light {
                if #available(macOS 26, *) {
                    warning.isHidden = capslock_led_set(light, true)
                } else {
                    warning.isHidden = capslock_led_set(light, false)
                }
            } else {
                capslock_led_restore()
                warning.isHidden = true
            }
            lastLight = state.light
        }
        let message: String
        if state.testing { message = "Testing Caps Lock light" }
        else if state.paused { message = "Blinking paused" }
        else if state.active == 1 { message = "1 active AI turn" }
        else if state.active > 1 { message = "\(state.active) active AI turns" }
        else if state.unavailable { message = "Codex history unavailable" }
        else { message = state.ready ? "No active turns" : "Starting monitor…" }
        status.title = message
        statusItem?.button?.toolTip = message
        statusItem?.button?.image = NSImage(systemSymbolName: state.light == nil ? "capslock" : "capslock.fill",
                                          accessibilityDescription: product)
        pause.state = state.paused ? .on : .off
        cycle = state.cycle
        let labels = ["Codex · Automatic"] + state.agents
        if connections.items.map(\.title) != labels {
            connections.removeAllItems()
            for label in labels { connections.addItem(withTitle: label, action: nil, keyEquivalent: "") }
        }
        if smoke && state.ready {
            receivedReady = true
            NSApp.terminate(nil)
        }
    }

    private func workerStopped() {
        capslock_led_restore()
        if !closing { status.title = workerError ?? "Activity monitor stopped" }
        if smoke && !closing { NSApp.terminate(nil) }
    }

    private func send(_ command: String) {
        if process.isRunning {
            try? input.fileHandleForWriting.write(contentsOf: Data((command + "\n").utf8))
        }
    }

    @objc private func togglePause() { send("pause") }
    @objc private func testLight() { send("test") }
    @objc private func requestAccess() { _ = CGRequestListenEventAccess() }
    @objc private func setSpeed(_ sender: NSMenuItem) { send("speed \(sender.tag)") }

    @objc private func customSpeed() {
        let alert = NSAlert()
        alert.messageText = "Seconds per blink"
        alert.informativeText = "Enter a value from 0.5 to 10."
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 180, height: 24))
        field.stringValue = String(Double(cycle) / 1000)
        alert.accessoryView = field
        alert.addButton(withTitle: "Save")
        alert.addButton(withTitle: "Cancel")
        NSApp.activate(ignoringOtherApps: true)
        alert.window.initialFirstResponder = field
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        guard let value = Double(field.stringValue.replacingOccurrences(of: ",", with: ".")),
              (0.5...10).contains(value) else {
            showError("Enter a blink speed from 0.5 to 10 seconds.")
            return
        }
        send("speed \(Int((value * 1000).rounded()))")
    }

    func menuWillOpen(_ menu: NSMenu) {
        let service = SMAppService.mainApp
        startup.state = service.status == .enabled ? .on : service.status == .requiresApproval ? .mixed : .off
        for item in speeds.items { item.state = item.tag == cycle ? .on : .off }
        if let custom = speeds.items.last {
            let customSelected = ![500, 1000, 2000].contains(cycle)
            custom.state = customSelected ? .on : .off
            custom.title = customSelected ? "Custom (\(Double(cycle) / 1000) s)…" : "Custom…"
        }
    }

    @objc private func toggleStartup() {
        let service = SMAppService.mainApp
        do {
            switch service.status {
            case .enabled: try service.unregister()
            case .requiresApproval: SMAppService.openSystemSettingsLoginItems()
            default: try service.register()
            }
        } catch { showError(error.localizedDescription) }
    }

    private func showError(_ message: String) {
        let alert = NSAlert()
        alert.messageText = product
        alert.informativeText = message
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }

    func applicationWillTerminate(_ notification: Notification) {
        closing = true
        capslock_led_restore()
        send("quit")
        try? input.fileHandleForWriting.close()
        if smoke && !receivedReady { exit(1) }
    }
}

signal(SIGPIPE, SIG_IGN)
let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let indicator = Indicator()
app.delegate = indicator
app.run()
