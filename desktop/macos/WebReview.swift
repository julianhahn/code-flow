import AppKit
import WebKit

private final class ReviewFrame: NSWindow {
    var allowFixtureSize = false

    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        allowFixtureSize ? frameRect : super.constrainFrameRect(frameRect, to: screen)
    }
}

final class WebReviewWindow: NSObject, NSApplicationDelegate, WKScriptMessageHandlerWithReply, WKNavigationDelegate {
    private let window = ReviewFrame(contentRect: NSRect(x: 0, y: 0, width: 1240, height: 800),
        styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
    private let service = ReviewService()
    private let discovery = ReviewService()
    private var web: WKWebView!
    private var loadingPage = true
    private var cancellationFiles: [String: URL] = [:]
    private let smoke = CommandLine.arguments.contains("--desktop-smoke")
    private let readOnlyOperations: Set<String> = ["ping", "recent", "pr-options", "branch-options", "check-update", "revision"]
    private let reviewOperations: Set<String> = [
        "resume-cached", "pr-overview", "pr-review-prompt", "open", "select", "step", "navigate", "folders", "approve", "evidence-approve",
        "search", "theme", "code-font-size", "open-in-zed", "history", "ask", "conversations",
        "hide-thread", "notes", "save-note", "definition", "generate-diagrams", "install-update"
    ]

    func applicationDidFinishLaunching(_ notification: Notification) {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.userContentController.addScriptMessageHandler(self, contentWorld: .page, name: "review")
        web = WKWebView(frame: .zero, configuration: config)
        web.navigationDelegate = self
        web.allowsMagnification = false
        window.contentView = web
        window.title = ProcessInfo.processInfo.environment["CODE_FLOW_WINDOW_TITLE"] ?? "Code Flow — Review"
        window.minSize = NSSize(width: 720, height: 480)
        window.allowFixtureSize = captureDirectory != nil
        if window.allowFixtureSize {
            window.setContentSize(captureSize)
        }
        window.center()
        window.makeKeyAndOrderFront(nil)
        if !window.allowFixtureSize, window.isZoomable { window.zoom(nil) }
        NSApp.activate(ignoringOtherApps: true)
        web.loadHTMLString(reviewPage, baseURL: nil)
        if smoke {
            DispatchQueue.main.asyncAfter(deadline: .now() + 70) {
                fputs("The desktop review window did not finish loading.\n", stderr)
                exit(EXIT_FAILURE)
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        if loadingPage, action.targetFrame?.isMainFrame == true, action.request.url?.absoluteString == "about:blank" {
            loadingPage = false
            decisionHandler(.allow)
        } else {
            decisionHandler(.cancel)
        }
    }

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage,
                               replyHandler: @escaping (Any?, String?) -> Void) {
        guard message.frameInfo.isMainFrame, let request = message.body as? Message,
              let operation = request["op"] as? String else {
            replyHandler(nil, "Invalid review request.")
            return
        }
        switch operation {
        case "startup-mode":
            replyHandler(["smoke": smoke,
                          "fixture": smoke && ProcessInfo.processInfo.environment["CODE_FLOW_MACOS_REVIEW_FIXTURE"] == "1"], nil)
        case "ready":
            replyHandler(NSNull(), nil)
            if smoke { verifyWindow() }
        case "advance-fixture":
            let environment = ProcessInfo.processInfo.environment
            guard smoke, environment["CODE_FLOW_MACOS_REVIEW_FIXTURE"] == "1",
                  let home = environment["HOME"] else {
                replyHandler(nil, "No review fixture is active.")
                return
            }
            let directory = URL(fileURLWithPath: home, isDirectory: true)
            guard directory.lastPathComponent.hasPrefix("code-flow-macos-review-"),
                  FileManager.default.fileExists(atPath: directory.appendingPathComponent("pr-next.json").path) else {
                replyHandler(nil, "No fixture revision is available.")
                return
            }
            do {
                try Data().write(to: directory.appendingPathComponent("revision-ready"), options: .atomic)
                replyHandler(NSNull(), nil)
            } catch { replyHandler(nil, error.localizedDescription) }
        case "capture-fixture":
            guard let argument = request["name"] as? String,
                  argument.range(of: #"^[a-z][a-z0-9-]*$"#, options: .regularExpression) != nil,
                  let directory = captureDirectory else {
                replyHandler(nil, "No fixture capture directory is available.")
                return
            }
            captureFixture(to: directory.appendingPathComponent(argument + ".png"), replyHandler)
        case "cancel":
            guard let operation = request["operation"] as? String, let path = cancellationFiles[operation] else {
                replyHandler(nil, "No operation is running.")
                return
            }
            do {
                try Data().write(to: path, options: .atomic)
                replyHandler(NSNull(), nil)
            } catch { replyHandler(nil, error.localizedDescription) }
        case "copy":
            guard let text = request["text"] as? String else {
                replyHandler(nil, "Missing text to copy.")
                return
            }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(text, forType: .string)
            replyHandler(NSNull(), nil)
        case "view-pr":
            guard let repo = request["repo"] as? String,
                  repo.range(of: #"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"#, options: .regularExpression) != nil,
                  let number = request["pr"] as? Int, number > 0,
                  let url = URL(string: "https://github.com/\(repo)/pull/\(number)") else {
                replyHandler(nil, "Missing pull request URL.")
                return
            }
            NSWorkspace.shared.open(url)
            replyHandler(NSNull(), nil)
        case "push":
            confirmPush(request, replyHandler)
        case "import-flow":
            importFlow(replyHandler)
        default:
            if readOnlyOperations.contains(operation) {
                forward(request, through: discovery, replyHandler)
            } else if reviewOperations.contains(operation) {
                forward(request, through: service, replyHandler)
            } else {
                replyHandler(nil, "Unknown desktop review request.")
            }
        }
    }

    private func forward(_ message: Message, through service: ReviewService,
                         _ reply: @escaping (Any?, String?) -> Void) {
        let operation = message["op"] as? String ?? ""
        var request = message
        let cancellable = operation == "ask" || operation == "generate-diagrams"
        if cancellable {
            guard cancellationFiles[operation] == nil else {
                reply(nil, "This operation is already running.")
                return
            }
            let token = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
            let path = FileManager.default.temporaryDirectory.appendingPathComponent("code-flow-cancel-" + token)
            cancellationFiles[operation] = path
            request["cancel_token"] = token
        }
        service.send(request) { result in
            if cancellable, let path = self.cancellationFiles.removeValue(forKey: operation) {
                try? FileManager.default.removeItem(at: path)
            }
            switch result {
            case .success(let value):
                reply(value ?? NSNull(), nil)
                if request["op"] as? String == "install-update" { NSApp.terminate(nil) }
            case .failure(let error):
                reply(nil, error.localizedDescription)
            }
        }
    }

    private func confirmPush(_ request: Message, _ reply: @escaping (Any?, String?) -> Void) {
        let alert = NSAlert()
        alert.messageText = "Push the reviewed edit to GitHub?"
        alert.addButton(withTitle: "Keep reviewing")
        alert.addButton(withTitle: "Push edit")
        alert.beginSheetModal(for: window) { response in
            if response == .alertSecondButtonReturn {
                self.forward(request, through: self.service, reply)
            } else { reply(NSNull(), nil) }
        }
    }

    private func importFlow(_ reply: @escaping (Any?, String?) -> Void) {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.message = "Choose a Flowgen JSON file."
        panel.beginSheetModal(for: window) { response in
            if response == .OK, let url = panel.url {
                self.forward(["op": "import-flow", "path": url.path], through: self.service, reply)
            } else { reply(NSNull(), nil) }
        }
    }

    private var captureDirectory: URL? {
        guard smoke, ProcessInfo.processInfo.environment["CODE_FLOW_MACOS_REVIEW_FIXTURE"] == "1",
              let path = ProcessInfo.processInfo.environment["CODE_FLOW_MACOS_CAPTURE_DIR"] else { return nil }
        return URL(fileURLWithPath: path, isDirectory: true)
    }

    private var captureSize: NSSize {
        let wide = ProcessInfo.processInfo.environment["CODE_FLOW_MACOS_WIDE"] == "1"
        return wide ? NSSize(width: 3840, height: 2160) : NSSize(width: 1920, height: 1009)
    }

    private func captureFixture(to url: URL, attempts: Int = 3, _ reply: @escaping (Any?, String?) -> Void) {
        let config = WKSnapshotConfiguration()
        let size = captureSize
        config.snapshotWidth = NSNumber(value: size.width)
        config.afterScreenUpdates = true
        web.takeSnapshot(with: config) { image, error in
            guard let tiff = image?.tiffRepresentation,
                  let original = NSBitmapImageRep(data: tiff)?.cgImage,
                  let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
                  let scaled = CGContext(data: nil, width: Int(size.width), height: Int(size.height), bitsPerComponent: 8,
                                         bytesPerRow: 0, space: colorSpace,
                                         bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else {
                if attempts > 1 {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) {
                        self.captureFixture(to: url, attempts: attempts - 1, reply)
                    }
                } else {
                    reply(nil, "\(url.lastPathComponent): " + (error?.localizedDescription ?? "Empty screenshot."))
                }
                return
            }
            scaled.interpolationQuality = .high
            scaled.draw(original, in: CGRect(origin: .zero, size: size))
            guard let frame = scaled.makeImage(),
                  let png = NSBitmapImageRep(cgImage: frame).representation(using: .png, properties: [:]) else {
                reply(nil, "Could not encode the fixture screenshot.")
                return
            }
            do {
                try png.write(to: url, options: .atomic)
                reply(NSNull(), nil)
            } catch { reply(nil, error.localizedDescription) }
        }
    }

    private func verifyWindow() {
        let environment = ProcessInfo.processInfo.environment
        let fixture = environment["CODE_FLOW_MACOS_REVIEW_FIXTURE"] == "1"
        let recording = fixture && environment["CODE_FLOW_MACOS_RECORDING"] == "1"
        let stress = fixture && environment["CODE_FLOW_MACOS_STRESS"] == "1"
        let definition = fixture && environment["CODE_FLOW_MACOS_TEST_DEFINITION"] == "1"
        web.callAsyncJavaScript(reviewSmoke, arguments: ["fixture": fixture, "recording": recording,
                                                       "capturing": captureDirectory != nil, "wide": captureSize.width == 3840,
                                                       "stress": stress, "definition": definition],
                                in: nil, in: .page) { result in
            switch result {
            case .success(let value) where value as? Bool == true:
                NSApp.terminate(nil)
            case .success(let value) where stress && value is String:
                print(value as! String)
                NSApp.terminate(nil)
            case .failure(let error):
                fputs("Desktop review smoke failed: \(error)\n", stderr)
                exit(EXIT_FAILURE)
            default:
                fputs("The desktop review smoke returned an unexpected result.\n", stderr)
                exit(EXIT_FAILURE)
            }
        }
    }
}
