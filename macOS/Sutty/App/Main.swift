import Foundation

@main
@MainActor
enum Main {
    static func main() {
        // Sutty remembers its tabs itself. The system would bring back "no window" after a crash, and
        // it would take the arguments for files to open.
        UserDefaults.standard.register(defaults: ["ApplePersistenceIgnoreState": true, "NSQuitAlwaysKeepsWindows": false,
                                                  "NSTreatUnknownArgumentsAsOpen": "NO"])
        // macOS starts a test with a host app this way. Its arguments are not for Sutty.
        let isTest = ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil
        let arguments = isTest ? [] : LaunchRequest.ownArguments(Array(CommandLine.arguments.dropFirst()))
        if arguments == [LaunchHost.argument] {
            guard let host = LaunchHost() else { exit(0) }
            (Launch.host, Launch.mode) = (host, .host)
            return SuttyApp.main()
        }
        let request = LaunchRequest.parse(arguments)
        if request.canForward {
            if let code = LaunchHost.forward(arguments, startHost: LaunchHost.startWindow) { exit(code) }
        } else if case .standard = request.action {
            Launch.host = LaunchHost()
        } else if let (text, code) = LaunchText.answer(request), isatty(STDOUT_FILENO) == 1 {
            // In a terminal the answer belongs there, not in a window.
            print(text)
            exit(code.rawValue)
        }
        if request.action != .standard { Launch.mode = .request(request) }
        SuttyApp.main()
    }
}
