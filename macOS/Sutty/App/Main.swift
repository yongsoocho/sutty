import Foundation

@main
@MainActor
enum Main {
    static func main() {
        // An app may open 256 files unless it asks for more. Each client of a tunnel takes up to five.
        var files = rlimit()
        if getrlimit(RLIMIT_NOFILE, &files) == 0, files.rlim_cur < 10_240 {
            files.rlim_cur = min(files.rlim_max, 10_240)
            setrlimit(RLIMIT_NOFILE, &files)
        }
        // Sutty remembers its tabs itself. The system would bring back "no window" after a crash, and
        // it would take the arguments for files to open.
        UserDefaults.standard.register(defaults: ["ApplePersistenceIgnoreState": true, "NSQuitAlwaysKeepsWindows": false,
                                                  "NSTreatUnknownArgumentsAsOpen": "NO"])
        // The arguments of a test host are not for Sutty.
        let arguments = AppFolder.isTestHost(ProcessInfo.processInfo.environment) ? [] : LaunchRequest.ownArguments(Array(CommandLine.arguments.dropFirst()))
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
