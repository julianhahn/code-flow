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

let application = NSApplication.shared
let delegate = WebReviewWindow()
application.setActivationPolicy(.regular)
application.delegate = delegate
application.run()
