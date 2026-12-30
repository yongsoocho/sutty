import Foundation
import Testing
@testable import Sutty

/// The first size of the window, the width of the panel beside the terminals, and which tabs a broadcast reaches.
@MainActor @Suite(.serialized) struct WindowTests {
    /// Without a size from the user the window opens at 1920 × 1080, or with as much of that as the screen has (R27 D5).
    @Test func theFirstWindowFitsTheScreen() {
        let large = CGSize(width: 2560, height: 1415), small = CGSize(width: 1512, height: 944)
        #expect(WindowSize.first(width: 0, height: 0, screen: large) == CGSize(width: 1920, height: 1080))
        #expect(WindowSize.first(width: 0, height: 0, screen: small) == small, "A small screen limits the default size")
        #expect(WindowSize.first(width: 1360, height: 850, screen: large) == CGSize(width: 1360, height: 850), "A chosen size stays as it is")
        #expect(WindowSize.first(width: 3000, height: 2000, screen: small) == small)
        #expect(WindowSize.first(width: 1360, height: 0, screen: nil) == WindowSize.standard, "Half a size is none")

        let screen = CGRect(x: 0, y: 0, width: 1920, height: 1055)
        #expect(WindowSize.placed(CGRect(x: 300, y: 300, width: 1920, height: 1080), in: screen) == screen)
        let inside = CGRect(x: 100, y: 60, width: 800, height: 600)
        #expect(WindowSize.placed(inside, in: screen) == inside)
        let second = CGRect(x: -1920, y: 0, width: 1920, height: 1040), there = CGRect(x: -1800, y: 60, width: 800, height: 600)
        #expect(WindowSize.placed(there, in: second) == there, "The window stays on its own screen")
    }

    /// Zero is a size that the user has not chosen. The panel then follows the window: 420 from 1600 on, otherwise 316 (R27 D2).
    @Test func sizesAreAutomaticUntilTheUserChoosesThem() throws {
        let fresh = AppSettings().normalized
        #expect(fresh.mainWindowWidth == 0 && fresh.mainWindowHeight == 0 && fresh.rightPanelWidth == 0)
        let earlier = try #require(AppSettings.read(Data(#"{"MainWindowWidth":1360,"MainWindowHeight":850,"RightPanelWidth":316}"#.utf8)))
        #expect(earlier.mainWindowWidth == 1360 && earlier.mainWindowHeight == 850 && earlier.rightPanelWidth == 316,
                "Sizes from an earlier version stay as they are")
        let odd = try #require(AppSettings.read(Data(#"{"MainWindowWidth":100,"MainWindowHeight":-5,"RightPanelWidth":9000}"#.utf8)))
        #expect(odd.mainWindowWidth == 720 && odd.mainWindowHeight == 0 && odd.rightPanelWidth == 800)

        #expect(MainView.panelWidth(chosen: 0, window: 1599) == 316 && MainView.panelWidth(chosen: 0, window: 1600) == 420)
        #expect(MainView.panelWidth(chosen: 0, window: 0) == 316, "Multi Command passes no window and keeps its width")
        #expect(MainView.panelWidth(chosen: 500, window: 2560) == 500 && MainView.panelWidth(chosen: 316, window: 2560) == 316,
                "A chosen width replaces the default in every window")
    }

    @Test func hostCardsFitTheDefaultPanels() {
        #expect(HostListView.columns(panelWidth: 300) == 1)
        #expect(HostListView.columns(panelWidth: 316) == 1)
        #expect(HostListView.columns(panelWidth: 420) == 2)
        #expect(HostListView.columns(panelWidth: 800) == 5)
    }

    /// The saved name belongs on the tab. It must not replace the login in S02.
    @Test func headerIdentifiesTheRemoteAccount() async throws {
        let endpoint = try #require(Endpoint(host: "example.test", port: 2222))
        let login = SSHLogin(endpoint: endpoint, user: "demo", method: .agent)
        let session = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: login))))
        session.displayName = "Alias"
        #expect(session.name.contains("Alias"))
        #expect(session.headerTitle == "SSH · demo@example.test:2222")
        await session.close()
    }

    /// Tabs that reach the same account on the same server by the same way run a broadcast once.
    @Test func aBroadcastReachesEachPlaceOnce() async throws {
        let workspace = Workspace()
        func tab(_ host: String, _ port: Int = 22, user: String = "u", route: SSHRoute = .direct) throws -> TerminalSession {
            let place = try #require(Endpoint(host: host, port: port))
            return workspace.add(.ssh(SSHRequest(target: SSHTarget(login: SSHLogin(endpoint: place, user: user, method: .agent), route: route))))
        }
        let proxy = ProxyServer(host: "Proxy.Example.Test", port: 1080)
        var sameProxy = proxy, ownLookup = proxy
        sameProxy.host = "proxy.example.test"
        ownLookup.resolvesNames = false
        let gate = SSHLogin(endpoint: try #require(Endpoint(host: "gate.example.test", port: 22)), user: "g", method: .agent)

        let first = try tab("a.example.test"), again = try tab("A.Example.Test"), otherUser = try tab("a.example.test", user: "v")
        let otherPort = try tab("a.example.test", 2222), far = try tab("a.example.test", route: .socks5(proxy))
        let farAgain = try tab("a.example.test", route: .socks5(sameProxy)), near = try tab("a.example.test", route: .socks5(ownLookup))
        let jump = try tab("a.example.test", route: .jump(gate)), jumpAgain = try tab("a.example.test", route: .jump(gate))
        let once = MultiCommand.once([first, again, otherUser, otherPort, far, farAgain, near, jump, jumpAgain])
        #expect(once.map(\.id) == [first, otherUser, otherPort, far, near, jump].map(\.id))
        #expect(MultiCommand.once([again, first]).map(\.id) == [again.id], "The first of the checked tabs runs it")
        await workspace.closeAll()
    }
}
