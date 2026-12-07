import AppKit

typealias Message = [String: Any]

final class ReviewService {
    enum Failure: LocalizedError {
        case noReply
        case request(String)
        var errorDescription: String? {
            switch self {
            case .noReply: return "The Code Flow review process stopped."
            case .request(let message): return message
            }
        }
    }

    private var process: Process?
    private var input: Pipe?
    private var output: Pipe?
    private var received = Data()
    private let worker = DispatchQueue(label: "Code Flow review")

    private func start() throws {
        let process = Process()
        let input = Pipe()
        let output = Pipe()
        let helper = Bundle.main.executableURL!.deletingLastPathComponent()
            .appendingPathComponent("code-flow-native")
        process.executableURL = helper
        process.arguments = ["--desktop-service"]
        process.standardInput = input
        process.standardOutput = output
        try process.run()
        self.process = process
        self.input = input
        self.output = output
        received = Data()
    }

    func send(_ request: Message, complete: @escaping (Result<Message?, Error>) -> Void) {
        worker.async { [self] in
            let result = Result { try call(request) }
            DispatchQueue.main.async { complete(result) }
        }
    }

    private func call(_ request: Message) throws -> Message? {
        if process?.isRunning != true { try start() }
        var packet = try JSONSerialization.data(withJSONObject: request)
        packet.append(10)
        try input!.fileHandleForWriting.write(contentsOf: packet)
        while let output {
            if let end = received.firstIndex(of: 10) {
                let body = received[..<end]
                let envelope = try JSONSerialization.jsonObject(with: Data(body)) as? Message
                received.removeSubrange(...end)
                if let error = envelope?["error"] as? String { throw Failure.request(error) }
                return envelope?["ok"] as? Message
            }
            let more = output.fileHandleForReading.availableData
            guard !more.isEmpty else { break }
            received.append(more)
        }
        throw Failure.noReply
    }
}

final class ReviewBackground: NSView {
    override var isOpaque: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.windowBackgroundColor.setFill()
        NSBezierPath(rect: dirtyRect).fill()
    }
}

final class ReviewWindow: NSObject, NSApplicationDelegate, NSTableViewDataSource, NSTableViewDelegate, NSTextFieldDelegate {
    private let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1240, height: 800),
        styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
    private let service = ReviewService()
    private let mode = NSPopUpButton()
    private let target = NSTextField()
    private let base = NSTextField(string: "origin/main")
    private let status = NSTextField(labelWithString: "")
    private let update = NSButton()
    private let rows = NSTableView()
    private let titleLabel = NSTextField(wrappingLabelWithString: "Open a pull request or branch")
    private let step = NSPopUpButton()
    private let path = NSTextField(labelWithString: "")
    private let diff = NSTextView()
    private let transcript = NSTextView()
    private let question = NSTextField()
    private let reviewAgent = NSButton()
    private var reviewDraft = false
    private let approve = NSButton()
    private let reviewSplit = NSSplitView()
    private let outerSplit = NSSplitView()
    private let chat = NSStackView()
    private var painting = false
    private var working = false
    private var selected = 0
    private var items: [Message] = []
    private var release: String?
    private var keyMonitor: Any?

    func applicationDidFinishLaunching(_ notification: Notification) {
        window.title = ProcessInfo.processInfo.environment["CODE_FLOW_WINDOW_TITLE"] ?? "Code Flow — Review"
        window.minSize = NSSize(width: 720, height: 480)
        mode.addItems(withTitles: ["Pull request", "Branch"])
        mode.target = self
        mode.action = #selector(changeMode)
        target.target = self
        target.action = #selector(openReview)
        target.placeholderString = "PR number or title"
        target.widthAnchor.constraint(equalToConstant: 170).isActive = true
        base.placeholderString = "Base branch"
        base.widthAnchor.constraint(equalToConstant: 120).isActive = true
        base.isHidden = true
        update.title = "Install update"
        update.target = self
        update.action = #selector(installUpdate)
        update.isHidden = true
        reviewAgent.title = "Review with agent"
        reviewAgent.target = self
        reviewAgent.action = #selector(composePrReview)
        reviewAgent.isHidden = true
        let toolbar = NSStackView(views: [mode, target, base, button("Open review", #selector(openReview)),
            button("Home", #selector(showHistory)), button("Chat", #selector(toggleChat)), reviewAgent, update, status])
        toolbar.alignment = .centerY
        status.lineBreakMode = .byTruncatingTail
        status.setContentHuggingPriority(.defaultLow, for: .horizontal)
        status.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        let root = NSStackView(views: [toolbar, outerSplit])
        root.orientation = .vertical
        root.alignment = .leading
        root.edgeInsets = NSEdgeInsets(top: 12, left: 12, bottom: 12, right: 12)
        root.translatesAutoresizingMaskIntoConstraints = false
        let view = ReviewBackground()
        window.contentView = view
        view.addSubview(root)
        NSLayoutConstraint.activate([
            root.topAnchor.constraint(equalTo: view.topAnchor), root.bottomAnchor.constraint(equalTo: view.bottomAnchor),
            root.leadingAnchor.constraint(equalTo: view.leadingAnchor), root.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            toolbar.widthAnchor.constraint(equalTo: outerSplit.widthAnchor),
            outerSplit.widthAnchor.constraint(equalTo: root.widthAnchor, constant: -24),
        ])
        setupReview()
        setupChat()
        outerSplit.isVertical = true
        outerSplit.dividerStyle = .thin
        outerSplit.addArrangedSubview(reviewSplit)
        outerSplit.addArrangedSubview(chat)
        chat.isHidden = true
        window.center()
        window.makeKeyAndOrderFront(nil)
        if window.isZoomable { window.zoom(nil) }
        window.contentView?.layoutSubtreeIfNeeded()
        reviewSplit.setPosition(reviewSplit.bounds.width * 0.44, ofDividerAt: 0)
        NSApp.activate(ignoringOtherApps: true)
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, self.window.isKeyWindow, self.window.firstResponder === self.rows else { return event }
            let modifiers = event.modifierFlags.intersection([.command, .control, .option, .shift])
            if modifiers == .command {
                guard event.keyCode == 123 || event.keyCode == 124 else { return event }
                self.navigate(event.keyCode == 123 ? -1 : 1, unit: "flow")
                return nil
            }
            guard modifiers.isEmpty else { return event }
            switch event.keyCode {
            case 36, 49, 9: self.approveReview()
            case 123: self.previous()
            case 124: self.next()
            case 125: self.navigate(1, unit: "step")
            case 126: self.navigate(-1, unit: "step")
            default: return event
            }
            return nil
        }
        if let output = ProcessInfo.processInfo.environment["CODE_FLOW_CAPTURE_DIR"] {
            captureReview(in: URL(fileURLWithPath: output, isDirectory: true))
            return
        }
        send(["op": "check-update"], quiet: true, done: { [weak self] reply in
            guard let self, let version = reply?["version"] as? String else { return }
            self.release = version
            self.update.title = "Install Code Flow \(version)"
            self.update.isHidden = false
        }, finished: { [weak self] in
            if CommandLine.arguments.contains("--desktop-smoke") {
                self?.send(["op": "ping"], done: { _ in NSApp.terminate(nil) })
            } else if let self {
                self.window.makeFirstResponder(self.target)
            }
        })
    }

    private func captureReview(in directory: URL) {
        window.appearance = NSAppearance(named: .aqua)
        window.setContentSize(NSSize(width: 1920, height: 1009))
        window.contentView?.layoutSubtreeIfNeeded()
        reviewSplit.setPosition(reviewSplit.bounds.width * 0.44, ofDividerAt: 0)
        saveCapture("startup", in: directory)
        send(["op": "resume-cached"], done: { [weak self] reply in
            guard let self, let reply else { exit(EXIT_FAILURE) }
            self.render(reply)
            self.saveCapture("review", in: directory)
            self.send(["op": "navigate", "unit": "step", "direction": 1], done: { [weak self] next in
                guard let self, let next, next["step"] as? Int == 1 else { exit(EXIT_FAILURE) }
                self.render(next)
                self.saveCapture("step", in: directory)
                self.toggleChat()
                self.saveCapture("sidebar", in: directory)
                NSApp.terminate(nil)
            }, finished: { [weak self] in
                if self?.chat.isHidden == true { exit(EXIT_FAILURE) }
            })
        }, finished: { [weak self] in
            if self?.items.isEmpty != false { exit(EXIT_FAILURE) }
        })
    }

    private func saveCapture(_ name: String, in directory: URL) {
        guard let content = window.contentView else { exit(EXIT_FAILURE) }
        content.layoutSubtreeIfNeeded()
        guard let bitmap = content.bitmapImageRepForCachingDisplay(in: content.bounds) else { exit(EXIT_FAILURE) }
        content.cacheDisplay(in: content.bounds, to: bitmap)
        guard let image = bitmap.representation(using: .png, properties: [:]) else { exit(EXIT_FAILURE) }
        do {
            try image.write(to: directory.appendingPathComponent("native-" + name + ".png"))
        } catch {
            fputs("Code Flow capture failed: \(error)\n", stderr)
            exit(EXIT_FAILURE)
        }
    }

    private func setupReview() {
        let mapScroll = NSScrollView()
        let column = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("review"))
        column.title = "Review map"
        rows.addTableColumn(column)
        rows.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        rows.usesAlternatingRowBackgroundColors = true
        rows.dataSource = self
        rows.delegate = self
        rows.rowHeight = 24
        mapScroll.documentView = rows
        mapScroll.hasVerticalScroller = true
        let code = editor(diff, wrap: false)
        titleLabel.font = .systemFont(ofSize: 23, weight: .semibold)
        titleLabel.setContentHuggingPriority(.defaultHigh, for: .vertical)
        path.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        path.lineBreakMode = .byTruncatingMiddle
        step.target = self
        step.action = #selector(chooseStep)
        step.isEnabled = false
        approve.target = self
        approve.action = #selector(approveReview)
        approve.title = "Approve and continue"
        approve.isEnabled = false
        let actions = NSStackView(views: [button("Previous", #selector(previous)),
            button("Next", #selector(next)), approve])
        let content = NSStackView(views: [titleLabel, step, path, code, actions])
        content.orientation = .vertical
        content.alignment = .leading
        content.edgeInsets = NSEdgeInsets(top: 7, left: 12, bottom: 0, right: 0)
        for child in [titleLabel, code, path] {
            child.widthAnchor.constraint(equalTo: content.widthAnchor, constant: -12).isActive = true
        }
        code.setContentHuggingPriority(.defaultLow, for: .vertical)
        code.heightAnchor.constraint(greaterThanOrEqualToConstant: 200).isActive = true
        mapScroll.widthAnchor.constraint(greaterThanOrEqualToConstant: 165).isActive = true
        reviewSplit.isVertical = true
        reviewSplit.dividerStyle = .thin
        reviewSplit.addArrangedSubview(mapScroll)
        reviewSplit.addArrangedSubview(content)
    }

    private func setupChat() {
        let conversation = editor(transcript, wrap: true)
        question.placeholderString = "Ask about the code"
        question.target = self
        question.action = #selector(ask)
        chat.orientation = .vertical
        chat.alignment = .leading
        chat.edgeInsets = NSEdgeInsets(top: 7, left: 10, bottom: 0, right: 0)
        let send = button("Send", #selector(ask))
        for child in [conversation, question, send] as [NSView] { chat.addArrangedSubview(child) }
        conversation.heightAnchor.constraint(greaterThanOrEqualToConstant: 140).isActive = true
        conversation.widthAnchor.constraint(equalTo: chat.widthAnchor, constant: -10).isActive = true
        question.widthAnchor.constraint(equalTo: conversation.widthAnchor).isActive = true
    }

    private func editor(_ text: NSTextView, wrap: Bool) -> NSScrollView {
        let scroll = NSScrollView()
        text.isEditable = false
        text.isSelectable = true
        text.isRichText = true
        text.textContainerInset = NSSize(width: 6, height: 6)
        text.isVerticallyResizable = true
        text.isHorizontallyResizable = !wrap
        text.textContainer?.widthTracksTextView = wrap
        text.textContainer?.containerSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.autoresizingMask = wrap ? [.width] : []
        text.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
        scroll.documentView = text
        scroll.hasVerticalScroller = true
        scroll.hasHorizontalScroller = !wrap
        scroll.borderType = .bezelBorder
        return scroll
    }

    private func button(_ text: String, _ selector: Selector) -> NSButton {
        NSButton(title: text, target: self, action: selector)
    }

    private func send(_ request: Message, quiet: Bool = false,
                      done: @escaping (Message?) -> Void, finished: (() -> Void)? = nil) {
        guard !working else { return }
        working = true
        if !quiet { status.stringValue = "Working…" }
        service.send(request) { [weak self] result in
            guard let self else { return }
            self.working = false
            switch result {
            case .success(let reply):
                if !quiet { self.status.stringValue = "" }
                done(reply)
            case .failure(let error):
                if !quiet { self.status.stringValue = error.localizedDescription }
            }
            finished?()
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    @objc private func changeMode() {
        base.isHidden = mode.indexOfSelectedItem != 1
        target.placeholderString = base.isHidden ? "PR number or title" : "Branch name"
    }

    @objc private func openReview() {
        if mode.indexOfSelectedItem == 0 {
            let query = target.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
            let digits = query.hasPrefix("#") ? String(query.dropFirst()) : query
            if let number = Int(digits), number > 0 {
                sendReview(["op": "open", "pr": number])
            } else {
                send(["op": "pr-options", "query": query]) { [weak self] reply in
                    self?.showPullRequestMatches(reply?["options"] as? [Message] ?? [])
                }
            }
        } else {
            sendReview(["op": "open", "branch": target.stringValue, "base": base.stringValue])
        }
    }

    @objc private func showHistory() {
        send(["op": "recent"], done: { [weak self] reply in
            let history = reply?["recent"] as? [Message] ?? []
            let cached = Set(reply?["cached_prs"] as? [Int] ?? [])
            let entries: [(Int, String)] = history.compactMap { item in
                guard item["mode"] as? String == "pr", let value = item["value"] as? String,
                      let number = Int(value), let title = item["title"] as? String else { return nil }
                return (number, title)
            }
            self?.choosePullRequest(entries, title: "Pull request history", cached: cached)
        })
    }

    private func showPullRequestMatches(_ matches: [Message]) {
        let options: [(Int, String)] = matches.compactMap { item in
            guard let number = item["number"] as? Int, let title = item["title"] as? String else { return nil }
            return (number, title)
        }
        choosePullRequest(options, title: "Find a pull request", cached: [])
    }

    private func choosePullRequest(_ options: [(Int, String)], title: String, cached: Set<Int>) {
        guard !options.isEmpty else {
            status.stringValue = "No pull requests to show."
            return
        }
        let picker = NSPopUpButton(frame: NSRect(x: 0, y: 0, width: 460, height: 28))
        picker.addItems(withTitles: options.map { entry in
            let prefix = cached.contains(entry.0) ? "Resume #" : "#"
            return prefix + "\(entry.0)  \(entry.1)"
        })
        let alert = NSAlert()
        alert.messageText = title
        alert.accessoryView = picker
        alert.addButton(withTitle: "Open")
        alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { [weak self] response in
            let index = picker.indexOfSelectedItem
            if response == .alertFirstButtonReturn && options.indices.contains(index) {
                let number = options[index].0
                self?.sendReview(["op": cached.contains(number) ? "resume-cached" : "open", "pr": number])
            }
        }
    }

    @objc private func installUpdate() {
        guard let release else { return }
        send(["op": "install-update", "version": release], done: { _ in NSApp.terminate(nil) })
    }

    @objc private func toggleChat() {
        chat.isHidden.toggle()
        if !chat.isHidden {
            outerSplit.setPosition(outerSplit.bounds.width * 0.75, ofDividerAt: 0)
            window.makeFirstResponder(question)
        }
    }

    @objc private func composePrReview() {
        send(["op": "pr-review-prompt"], done: { [weak self] reply in
            guard let self, let prompt = reply?["prompt"] as? String else { return }
            if self.chat.isHidden { self.toggleChat() }
            self.reviewDraft = true
            self.question.stringValue = prompt
            self.window.makeFirstResponder(self.question)
        })
    }

    @objc private func ask() {
        let text = question.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, !working else { return }
        let string = diff.string as NSString
        let selection = NSMaxRange(diff.selectedRange()) <= string.length ? string.substring(with: diff.selectedRange()) : ""
        transcript.textStorage?.append(NSAttributedString(string: "You\n\(text)\n\n"))
        question.stringValue = ""
        let wholePr = reviewDraft
        reviewDraft = false
        send(["op": "ask", "question": text, "selection": wholePr ? "" : selection, "review_preset": wholePr], done: { [weak self] reply in
            guard let self, let reply else { return }
            let begin = (self.transcript.string as NSString).length
            self.transcript.textStorage?.append(NSAttributedString(string: "Code Flow\n\(reply["answer"] ?? "")\n\n"))
            self.transcript.scrollRangeToVisible(NSRange(location: begin, length: 1))
            if let proposal = reply["diff"] as? String {
                self.showDraft(reply["target"] as? String ?? "Proposed edit", proposal)
            }
        })
    }

    private func showDraft(_ destination: String, _ proposal: String) {
        let alert = NSAlert()
        alert.messageText = destination
        alert.addButton(withTitle: "Keep reviewing")
        alert.addButton(withTitle: "Push edit")
        let preview = NSTextView()
        let scroll = editor(preview, wrap: false)
        scroll.frame = NSRect(x: 0, y: 0, width: 580, height: 340)
        preview.string = proposal
        alert.accessoryView = scroll
        alert.beginSheetModal(for: window) { [weak self] response in
            if response == .alertSecondButtonReturn {
                self?.send(["op": "push"], done: { _ in self?.status.stringValue = "Edit pushed. Reopen the review to load it." })
            }
        }
    }

    private func navigate(_ direction: Int, unit: String) {
        guard !items.isEmpty else { return }
        sendReview(["op": "navigate", "direction": direction, "unit": unit])
    }

    @objc private func previous() { navigate(-1, unit: "box") }
    @objc private func next() { navigate(1, unit: "box") }
    @objc private func chooseStep() {
        guard !painting, step.indexOfSelectedItem >= 0 else { return }
        sendReview(["op": "step", "index": step.indexOfSelectedItem])
    }
    @objc private func approveReview() {
        guard items.indices.contains(selected) else { return }
        sendReview(["op": "approve", "value": !(items[selected]["approved"] as? Bool ?? false)])
    }

    private func pick(_ index: Int) {
        guard !painting, items.indices.contains(index) else { return }
        sendReview(["op": "select", "index": index])
    }
    private func sendReview(_ request: Message) {
        send(request, done: { [weak self] reply in if let reply { self?.render(reply) } })
    }

    func numberOfRows(in tableView: NSTableView) -> Int { items.count }
    func tableViewSelectionDidChange(_ notification: Notification) { pick(rows.selectedRow) }
    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let item = items[row]
        let depth = min(item["depth"] as? Int ?? 0, 8)
        let label = (item["kind"] as? String == "file" ? item["path"] : item["title"]) as? String ?? ""
        let approved = item["approved"] as? Bool ?? false
        let flow = item["flow"] as? String ?? ""
        let startsFlow = row == 0 || flow != (items[row - 1]["flow"] as? String)
        let field = NSTextField(labelWithString: (startsFlow ? flow + "  ·  " : "")
            + String(repeating: "  ", count: depth) + (approved ? "✓  " : "○  ") + label)
        field.lineBreakMode = .byTruncatingTail
        field.toolTip = item["path"] as? String
        return field
    }

    private func render(_ reply: Message) {
        painting = true
        defer { painting = false }
        reviewAgent.isHidden = !(reply["pr"] is Int)
        if let number = reply["pr"] as? Int {
            mode.selectItem(at: 0)
            target.stringValue = String(number)
        } else {
            mode.selectItem(at: 1)
            target.stringValue = reply["branch"] as? String ?? ""
        }
        base.stringValue = reply["base"] as? String ?? ""
        changeMode()
        items = reply["items"] as? [Message] ?? []
        selected = reply["selected"] as? Int ?? 0
        let selectedItem = items.indices.contains(selected) ? items[selected] : nil
        rows.reloadData()
        if selectedItem != nil {
            rows.selectRowIndexes(IndexSet(integer: selected), byExtendingSelection: false)
            rows.scrollRowToVisible(selected)
        }
        step.removeAllItems()
        let steps = reply["steps"] as? [String] ?? []
        step.addItems(withTitles: steps)
        if !steps.isEmpty { step.selectItem(at: reply["step"] as? Int ?? 0) }
        step.isEnabled = steps.count > 1
        titleLabel.stringValue = step.titleOfSelectedItem ?? selectedItem?["title"] as? String ?? "No changes in this review"
        path.stringValue = reply["path"] as? String ?? ""
        status.stringValue = "\(reply["approved"] ?? 0) / \(reply["boxes"] ?? 0) boxes approved"
        approve.isEnabled = selectedItem != nil
        approve.title = selectedItem?["approved"] as? Bool == true ? "Undo approval" : "Approve and continue"
        renderDiff(reply)
    }

    private func renderDiff(_ reply: Message) {
        let code = reply["diff"] as? String ?? ""
        let text = NSMutableAttributedString(string: code, attributes: [
            .font: NSFont.monospacedSystemFont(ofSize: 12, weight: .regular),
            .foregroundColor: NSColor.labelColor,
        ])
        let active = reply["row"] as? Int
        let lines = code.components(separatedBy: "\n")
        var offsets: [Int] = []
        var offset = 0
        var focus = 0
        let dark = window.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        for (row, line) in lines.enumerated() {
            offsets.append(offset)
            let count = line.utf16.count
            let range = NSRange(location: offset, length: count)
            offset += count + 1
            if row == active {
                text.addAttribute(.backgroundColor, value: NSColor.systemBlue.withAlphaComponent(dark ? 0.42 : 0.18), range: range)
                focus = range.location
            } else if line.hasPrefix("+") || line.hasPrefix("-") {
                let color = line.hasPrefix("+") ? NSColor.systemGreen : NSColor.systemRed
                text.addAttribute(.backgroundColor, value: color.withAlphaComponent(0.13), range: range)
            }
        }
        for span in (reply["syntax"] as? [[Any]] ?? []) {
            guard let kind = span[0] as? String, let row = span[1] as? Int,
                  let start = span[2] as? Int, let end = span[3] as? Int, lines.indices.contains(row) else { continue }
            let source = lines[row].unicodeScalars
            let left = String(source.prefix(start)).utf16.count
            let size = String(source.prefix(end)).utf16.count - left
            let range = NSRange(location: offsets[row] + left, length: size)
            let color: NSColor
            switch kind {
            case "definition", "call": color = dark ? .systemTeal : .systemBlue
            case "keyword": color = .systemPurple
            case "string": color = dark ? .systemGreen : NSColor(srgbRed: 0.16, green: 0.35, blue: 0.11, alpha: 1)
            case "type": color = dark ? .systemCyan : NSColor(srgbRed: 0.0, green: 0.38, blue: 0.45, alpha: 1)
            case "constant": color = dark ? .systemOrange : .systemBrown
            case "comment": color = .secondaryLabelColor
            default: continue
            }
            text.addAttribute(.foregroundColor, value: color, range: range)
            if kind == "definition" {
                text.addAttribute(.font, value: NSFont.monospacedSystemFont(ofSize: 12, weight: .bold), range: range)
            }
        }
        diff.textStorage?.setAttributedString(text)
        diff.setSelectedRange(NSRange(location: focus, length: 0))
        diff.scrollRangeToVisible(NSRange(location: focus, length: 0))
    }
}

let application = NSApplication.shared
let delegate = ReviewWindow()
application.setActivationPolicy(.regular)
application.delegate = delegate
application.run()
