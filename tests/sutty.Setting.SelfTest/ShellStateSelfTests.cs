using sutty.UI.Helpers;
using sutty.UI.Services;
using sutty.UI.ViewModels;

internal static class ShellStateSelfTests
{
    public static void Run()
    {
        InitialStateIsGlobalHome();
        DetailsPaneWidthPreservesUserIntent();
        FirstWindowFitsTheWorkArea();
        AcceleratorMapIsStable();
        TabNamePrefersSavedNameThenHostName();
        TerminalPathLeavesTheTabAndKeepsItsTail();
        SameAcceleratorClosesTheOpenPage();
        PersistedTerminalModeMapsToWorkspaceSection();
        ConnectionPersistenceRequiresSuccessAndConsent();
        SessionSectionsFollowTheActiveWorkspace();
        SwitchingTabsPreservesOpenTools();
        MultiCommandOwnsTheCenterWhileRetainingSessionState();
        InvalidEnumValuesAreRejected();
        ForgettingOnlyClearsTheActiveWorkspace();
        Console.WriteLine("Shell state and navigation self-tests passed.");
    }

    private static void TabNamePrefersSavedNameThenHostName()
    {
        const string endpoint = "192.0.2.10:13001";
        static string Label(string endpoint, string? name, string? host = null) =>
            TerminalPathText.TabIdentity(endpoint, name, host).Label;

        Assert(Label(endpoint, null) == endpoint, "nothing known shows the endpoint");
        Assert(Label(endpoint, " ", "web-01") == "web-01 (192.0.2.10)",
            "a blank saved name yields to the host name");
        Assert(Label(endpoint, "개발 서버") == "개발 서버 (192.0.2.10)" &&
               Label(endpoint, "개발 서버", "web-01") == "개발 서버 (192.0.2.10)",
            "a late host name never replaces the saved name");
        Assert(Label(endpoint, "192.0.2.10") == endpoint &&
               Label(endpoint, "개발 (192.0.2.10)") == "개발 (192.0.2.10)" &&
               Label(endpoint, "backup 192.0.2.100") == "backup 192.0.2.100 (192.0.2.10)",
            "the address is shown once and only a whole address counts");
        Assert(Label("web-01:22", null, "web-01") == "web-01:22" &&
               Label("web.example:22", null, "web-01") == "web-01 (web.example)",
            "a name endpoint is shown as entered and no address is guessed");
        Assert(TerminalPathText.CustomName("root@192.0.2.10", "root", "192.0.2.10") == "" &&
               TerminalPathText.CustomName(null, "root", "192.0.2.10") == "" &&
               TerminalPathText.CustomName(" 개발 서버 ", "root", "192.0.2.10") == "개발 서버",
            "the generated user@host is not a chosen name");
        Assert(TerminalPathText.ReceivedHost("web-01.example") == "web-01.example", "a host name is accepted");
        foreach (var host in new[] { null, "", "192.0.2.10", "[2001:db8::1]", "localhost", "localhost.localdomain",
                     "web 01", "web\u202e01", new string('a', 254) })
            Assert(TerminalPathText.ReceivedHost(host) == "", "an address or malformed host names nothing");
    }

    private static void TerminalPathLeavesTheTabAndKeepsItsTail()
    {
        var first = TerminalPathText.TabIdentity("192.168.0.10:22", "  운영 DB 01 ");
        var second = TerminalPathText.TabIdentity("[2001:db8::1]:22", "운영 DB 01");
        Assert(first == ("운영 DB 01 (192.168.0.10)", "운영 DB 01 (192.168.0.10) · 192.168.0.10:22") &&
               second == ("운영 DB 01 (2001:db8::1)", "운영 DB 01 (2001:db8::1) · [2001:db8::1]:22"),
            "identical custom names retain distinct destinations in the tab and tooltip");
        Assert(TerminalPathText.TabIdentity("host:22", " ") == ("host:22", "host:22") &&
               TerminalPathText.TabIdentity("host:23", null) == ("host:23", "host:23"),
            "unnamed tabs retain the default port");
        Assert(TerminalPathText.ReceivedPath(null) == "" &&
               TerminalPathText.ReceivedPath(new string('x', 4097)) == "" &&
               TerminalPathText.ReceivedPath("/a\u0007b\u200b/😀") == "/ab/😀",
            "missing and oversized paths clear the label and controls are removed");
        foreach (var length in new[] { 255, 256, 257, 320, 4096 })
        {
            const string tail = "/배포/😀/current";
            var directory = "/" + new string('a', length - tail.Length - 1) + tail;
            Assert(TerminalPathText.ReceivedPath(directory) == directory,
                "the directory has its own limit independent of the title");
        }

        // One unit per character, so the width is the number of characters that fit.
        static double Width(string text) => text.Length;
        const string path = "/srv/www/releases/current";
        Assert(TerminalPathText.FitTail(path, 40, Width) == path,
            "a path that fits is shown whole");
        Assert(TerminalPathText.FitTail(path, 9, Width) == "…/current",
            "a long path keeps its last directory behind a leading ellipsis");
        Assert(TerminalPathText.FitTail(path, 1, Width) == "…" &&
               TerminalPathText.FitTail(path, 0.5, Width) == "…",
            "no room leaves only the ellipsis");
        Assert(TerminalPathText.FitTail("", 10, Width) == "" &&
               TerminalPathText.FitTail(null, 10, Width) == "",
            "an unknown path is empty");
        Assert(TerminalPathText.FitTail("/a/😀b", 3, Width) == "…b",
            "the cut never splits a surrogate pair");
        Assert(TerminalPathText.FitMiddle(path, 40, Width) == path &&
               TerminalPathText.FitMiddle(path, 16, Width) == "/srv/ww…/current",
            "a long path loses its middle and keeps its last directory");
        Assert(TerminalPathText.FitMiddle(path, 9, Width) == "…/current" &&
               TerminalPathText.FitMiddle(path, 5, Width) == "…rent",
            "with little room the end of the path wins");
        Assert(TerminalPathText.FitMiddle(@"C:\Users\dev\projects\api", 12, Width) == @"C:\User…\api" &&
               TerminalPathText.FitMiddle("/a😀bcd/e", 5, Width) == "/a…/e" &&
               TerminalPathText.FitMiddle(null, 5, Width) == "",
            "Windows paths, surrogate pairs and unknown paths are handled");
    }

    private static void DetailsPaneWidthPreservesUserIntent()
    {
        var width = new DetailsPaneWidthState();
        width.Restore(720);
        Assert(width.ApplyLayout(300, 560) == 560 && width.PreferredWidth == 720,
            "narrow layout does not persist its temporary width");
        Assert(!width.CaptureResize(560),
            "deferred layout notifications do not count as a user resize");
        Assert(width.ApplyLayout(280, 420) == 420 && width.PreferredWidth == 720,
            "Multi Command layout does not replace the normal preferred width");
        Assert(width.ApplyLayout(300, 800) == 720,
            "widening the window restores the user's preferred width");
        Assert(width.CaptureResize(650) && width.PreferredWidth == 650 &&
               !width.CaptureResize(650),
            "a splitter resize updates the preference once");
        Assert(width.ApplyLayout(300, 500) == 500 && width.PreferredWidth == 650 &&
               width.ApplyLayout(300, 800) == 650,
            "dragged preference survives subsequent responsive transitions");
        width.Restore(316);
        Assert(width.ApplyLayout(300, 800) == 316,
            "a valid legacy or typed width below 360 is respected");
        var fresh = new DetailsPaneWidthState();
        Assert(fresh.ApplyLayout(300, 800, 1599) == 316 && fresh.ApplyLayout(300, 800, 1600) == 420 &&
               fresh.ApplyLayout(280, 600) == 316 && fresh.PreferredWidth == 0,
            "an unchosen width follows the window and is not saved");
        Assert(!fresh.CaptureResize(316) && fresh.CaptureResize(500) && fresh.ApplyLayout(300, 800, 2560) == 500,
            "a chosen width replaces the default in every window");
        width.Restore(double.NaN);
        Assert(!width.CaptureResize(double.NaN) && !width.CaptureResize(0) &&
               width.PreferredWidth == 316,
            "invalid or unarranged width events cannot damage the preference");
        width.Restore(0);
        Assert(width.ApplyLayout(300, 800, 1920) == 420, "a settings reset returns to the default width");
    }

    private static void FirstWindowFitsTheWorkArea()
    {
        Assert(InitialWindowSize.Fit(0, 0, 1.5, 3840, 2088) == (2880, 1620), "the default size follows the display scale");
        Assert(InitialWindowSize.Fit(0, 0, 1, 1366, 728) == (1366, 688), "a small screen limits the default size");
        Assert(InitialWindowSize.Fit(1360, 850, 1.5, 3840, 2088) == (1360, 850), "a saved size stays as it is");
        Assert(InitialWindowSize.Place(300, 300, 1920, 1080, 0, 0, 1920, 1080) == (0, 0) &&
               InitialWindowSize.Place(-1800, 60, 800, 600, -1920, 0, 1920, 1040) == (-1800, 60),
            "the window stays inside its own monitor");
    }

    private static void ConnectionPersistenceRequiresSuccessAndConsent()
    {
        Assert(ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Success,
                saveAlreadyRequested: false,
                savedHostId: null),
            "successful one-off connection offers Saved Host persistence");
        Assert(!ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Success, false, null, launchOwned: true),
            "external SSH launches never offer Saved Host persistence");
        Assert(!ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Failed,
                saveAlreadyRequested: false,
                savedHostId: null) &&
               !ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Cancelled,
                saveAlreadyRequested: false,
                savedHostId: null),
            "failed and cancelled connections never offer persistence");
        Assert(!ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Success,
                saveAlreadyRequested: true,
                savedHostId: null) &&
               !ConnectionPersistencePolicy.ShouldOfferSave(
                ConnectionAttemptOutcome.Success,
                saveAlreadyRequested: false,
                savedHostId: "saved-host"),
            "existing or pre-requested profiles do not prompt twice");

        Assert(ConnectionPersistencePolicy.ShouldPersistProfile(
                ConnectionAttemptOutcome.Success,
                saveRequested: true),
            "successful opted-in connection can persist");
        Assert(!ConnectionPersistencePolicy.ShouldPersistProfile(
                ConnectionAttemptOutcome.Success,
                saveRequested: false) &&
               !ConnectionPersistencePolicy.ShouldPersistProfile(
                ConnectionAttemptOutcome.Failed,
                saveRequested: true) &&
               !ConnectionPersistencePolicy.ShouldPersistProfile(
                ConnectionAttemptOutcome.Cancelled,
                saveRequested: true),
            "declined, failed, and cancelled connections cannot persist");
    }

    private static void PersistedTerminalModeMapsToWorkspaceSection()
    {
        Assert(SessionWorkspaceViewModel.ResolveInitialSection("Terminal") ==
               SessionWorkspaceSection.Terminal,
            "Terminal setting opens Terminal workspace");
        Assert(SessionWorkspaceViewModel.ResolveInitialSection("Repl") ==
               SessionWorkspaceSection.Terminal,
            "legacy Repl setting keeps the initial shell visible");
        Assert(SessionWorkspaceViewModel.ResolveInitialSection(null) ==
               SessionWorkspaceSection.Terminal,
            "missing terminal setting uses Terminal workspace");

        var commands = new SessionWorkspaceViewModel(
            Guid.NewGuid(),
            "Commands first",
            "operator",
            "example.test",
            22,
            SessionWorkspaceSection.Commands);
        Assert(commands.CurrentSection == SessionWorkspaceSection.Commands &&
               commands.IsCommandsSelected,
            "workspace constructor preserves initial section");
    }

    private static void InitialStateIsGlobalHome()
    {
        var shell = new AppShellViewModel();

        Assert(shell.Mode == AppShellMode.Global, "shell initial mode");
        Assert(shell.GlobalPage == AppGlobalPage.Home, "shell initial Home page");
        Assert(shell.IsGlobalContentVisible && shell.IsSessionContentVisible,
            "Home opens beside the visible shell");
        Assert(!shell.HasActiveWorkspace && shell.ActiveWorkspace is null,
            "shell initial workspace");
        Assert(!shell.IsDetailsPaneOpen, "shell initial details pane");
    }

    private static void AcceleratorMapIsStable()
    {
        var expected = new[]
        {
            AppGlobalPage.Home,
            AppGlobalPage.Hosts,
            AppGlobalPage.Transfers,
            AppGlobalPage.Commands,
            AppGlobalPage.Assistant,
            AppGlobalPage.MultiCommand,
            AppGlobalPage.Settings,
        };

        for (var index = 0; index < expected.Length; index++)
        {
            var number = index + 1;
            Assert(NavigationService.TryGetGlobalPageForAccelerator(number, out var page),
                $"Alt+{number} is mapped");
            Assert(page == expected[index], $"Alt+{number} destination");
            Assert(NavigationService.GetAcceleratorNumber(page) == number,
                $"Alt+{number} reverse mapping");
        }

        Assert(!NavigationService.TryGetGlobalPageForAccelerator(0, out _),
            "Alt+0 is not a global destination");
        Assert(!NavigationService.TryGetGlobalPageForAccelerator(8, out _) &&
               !NavigationService.TryGetGlobalPageForAccelerator(9, out _),
            "Alt+8 and Alt+9 are not global destinations");

        Assert(NavigationService.TryGetSessionSectionForAccelerator(8, out var terminal) &&
               terminal == SessionWorkspaceSection.Terminal,
            "Alt+8 maps to the selected SSH Terminal");
        Assert(NavigationService.TryGetSessionSectionForAccelerator(9, out var files) &&
               files == SessionWorkspaceSection.Files,
            "Alt+9 maps to the selected SSH Files");
        Assert(!NavigationService.TryGetSessionSectionForAccelerator(7, out _),
            "Alt+7 is not a session destination");
    }

    private static void SameAcceleratorClosesTheOpenPage()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);

        navigation.NavigateGlobal(AppGlobalPage.Hosts);
        Assert(navigation.IsGlobalPageOpen(AppGlobalPage.Hosts),
            "the page on screen closes on its own shortcut");
        Assert(!navigation.IsGlobalPageOpen(AppGlobalPage.Transfers),
            "another shortcut switches pages instead of closing");

        navigation.NavigateGlobal(AppGlobalPage.Transfers);
        Assert(navigation.IsGlobalPageOpen(AppGlobalPage.Transfers) &&
               !navigation.IsGlobalPageOpen(AppGlobalPage.Hosts),
            "switching pages moves the open state with it");

        navigation.ActivateSession(null);
        Assert(!navigation.IsGlobalPageOpen(AppGlobalPage.Transfers),
            "a closed page opens again on the next press");
    }

    private static void SessionSectionsFollowTheActiveWorkspace()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);
        var workspace = CreateWorkspace();

        Assert(workspace.CurrentSection == SessionWorkspaceSection.Terminal &&
               workspace.IsTerminalSelected,
            "session workspace starts in Terminal");
        Assert(workspace.ConnectionIdentity == "operator@example.test:2222",
            "session workspace credential-free identity");

        navigation.ActivateSession(workspace);
        Assert(shell.Mode == AppShellMode.Session &&
               shell.IsSessionContentVisible &&
               !shell.IsGlobalContentVisible &&
               ReferenceEquals(shell.ActiveWorkspace, workspace),
            "activate SSH workspace");

        foreach (var page in Enum.GetValues<AppGlobalPage>())
        {
            navigation.NavigateGlobal(page);
            Assert(shell.IsSessionContentVisible == (page is not (AppGlobalPage.Settings or AppGlobalPage.MultiCommand)) &&
                   shell.IsFullPageVisible == (page == AppGlobalPage.Settings) && shell.IsGlobalContentVisible &&
                   shell.IsMultiCommandVisible == (page == AppGlobalPage.MultiCommand) &&
                   ReferenceEquals(shell.ActiveWorkspace, workspace),
                $"{page} preserves the active session and selects the appropriate central content");
        }

        navigation.NavigateWorkspace(workspace, SessionWorkspaceSection.Files);
        Assert(workspace.CurrentSection == SessionWorkspaceSection.Files && workspace.IsFilesSelected,
            "navigate to Files");
        navigation.NavigateWorkspace(workspace, SessionWorkspaceSection.Commands);
        Assert(workspace.CurrentSection == SessionWorkspaceSection.Commands && workspace.IsCommandsSelected,
            "navigate to Commands");
        navigation.NavigateWorkspace(workspace, SessionWorkspaceSection.Tunnels);
        Assert(workspace.CurrentSection == SessionWorkspaceSection.Tunnels && workspace.IsTunnelsSelected,
            "navigate to Tunnels");
        navigation.NavigateWorkspace(workspace, SessionWorkspaceSection.Terminal);
        Assert(workspace.CurrentSection == SessionWorkspaceSection.Terminal && workspace.IsTerminalSelected,
            "return to Terminal");
    }

    private static void SwitchingTabsPreservesOpenTools()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);
        var first = CreateWorkspace();
        var second = CreateWorkspace();
        navigation.ActivateSession(first);
        foreach (var page in Enum.GetValues<AppGlobalPage>())
        {
            navigation.NavigateGlobal(page);
            navigation.SetDetailsPaneOpen(page != AppGlobalPage.Settings);
            navigation.SwitchSession(second);
            Assert(ReferenceEquals(shell.ActiveWorkspace, second) &&
                   shell.Mode == AppShellMode.Global && shell.GlobalPage == page &&
                   shell.IsDetailsPaneOpen == (page != AppGlobalPage.Settings),
                $"SSH tab switch preserves {page} and its pane");
            navigation.SwitchSession(null);
            Assert(shell.ActiveWorkspace is null && shell.GlobalPage == page &&
                   shell.Mode == AppShellMode.Global &&
                   shell.IsFullPageVisible == (page == AppGlobalPage.Settings),
                $"local tab switch preserves {page}");
        }

        foreach (var section in new[] { SessionWorkspaceSection.Files,
                     SessionWorkspaceSection.Commands, SessionWorkspaceSection.Tunnels })
        {
            navigation.NavigateWorkspace(first, section);
            navigation.SwitchSession(second);
            Assert(second.CurrentSection == section && shell.Mode == AppShellMode.Session,
                $"SSH tool {section} follows the selected SSH tab");
            navigation.SwitchSession(null);
            Assert(navigation.SessionSection == section,
                $"local tab retains {section} intent");
            navigation.SwitchSession(first);
            Assert(first.CurrentSection == section, $"returning to SSH restores {section}");
        }
        navigation.ActivateSession(null);
        Assert(navigation.SessionSection == SessionWorkspaceSection.Terminal,
            "explicit return to local shell closes the supporting tool");

        // Two sessions side by side: moving between their panes changes neither one's tool.
        first.SelectSection(SessionWorkspaceSection.Files);
        second.SelectSection(SessionWorkspaceSection.Terminal);
        navigation.ActivateSession(first);
        navigation.SetDetailsPaneOpen(false);
        navigation.FocusSession(second);
        Assert(ReferenceEquals(shell.ActiveWorkspace, second) &&
               first.CurrentSection == SessionWorkspaceSection.Files &&
               second.CurrentSection == SessionWorkspaceSection.Terminal,
            "a pane change keeps the tool open in each session");
        navigation.FocusSession(first);
        navigation.FocusSession(null);
        Assert(shell.ActiveWorkspace is null && navigation.SessionSection == SessionWorkspaceSection.Terminal,
            "a pane with a local shell or no tab does not open the other pane's tool");
        navigation.NavigateGlobal(AppGlobalPage.Commands);
        navigation.FocusSession(second);
        Assert(shell.Mode == AppShellMode.Global && shell.GlobalPage == AppGlobalPage.Commands,
            "a pane change keeps the open page");
        CommandResultsRespectLaterNavigation();
    }

    // MainWindow opens a finished command's results only while the revision is unchanged.
    private static void CommandResultsRespectLaterNavigation()
    {
        (NavigationService Navigation, SessionWorkspaceViewModel A, SessionWorkspaceViewModel B, long Started) Start()
        {
            var navigation = new NavigationService(new AppShellViewModel());
            var (a, b) = (CreateWorkspace(), CreateWorkspace());
            navigation.ActivateSession(b);
            navigation.ActivateSession(a);
            navigation.NavigateGlobal(AppGlobalPage.Commands);
            return (navigation, a, b, navigation.Revision);
        }

        var (idle, a, _, started) = Start();
        idle.FocusSession(a);
        idle.SwitchSession(a);
        idle.NavigateGlobal(AppGlobalPage.Commands);
        Assert(idle.Revision == started, "results open when the user stayed where the command started");

        var moves = new (string Name, Action<NavigationService, SessionWorkspaceViewModel, SessionWorkspaceViewModel> Move)[]
        {
            ("another pane", (navigation, _, b) => navigation.FocusSession(b)),
            ("another tab and its Files", (navigation, _, b) =>
                navigation.NavigateWorkspace(b, SessionWorkspaceSection.Files)),
            ("another pane and back", (navigation, a, b) => { navigation.FocusSession(b); navigation.FocusSession(a); }),
            ("another tool of the same session", (_, a, _) => a.SelectSection(SessionWorkspaceSection.Files)),
            ("a tool opened and closed again", (_, a, _) =>
            {
                a.SelectSection(SessionWorkspaceSection.Files);
                a.SelectSection(SessionWorkspaceSection.Terminal);
            }),
            ("a local shell", (navigation, _, _) => navigation.FocusSession(null)),
            ("Settings", (navigation, _, _) => navigation.NavigateGlobal(AppGlobalPage.Settings)),
            ("Multi Command", (navigation, _, _) => navigation.NavigateGlobal(AppGlobalPage.MultiCommand)),
            ("the closed panel", (navigation, a, _) => navigation.ActivateSession(a)),
            ("a closed session", (navigation, a, _) => navigation.ForgetWorkspace(a)),
        };
        foreach (var (name, move) in moves)
        {
            var (navigation, first, second, before) = Start();
            move(navigation, first, second);
            Assert(navigation.Revision != before, $"late results do not replace {name}");
        }

        var (left, old, current, _) = Start();
        left.FocusSession(current);
        var now = left.Revision;
        old.SelectSection(SessionWorkspaceSection.Files);
        Assert(left.Revision == now, "a session that is no longer active is not the user's navigation");
    }

    private static void MultiCommandOwnsTheCenterWhileRetainingSessionState()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);
        var workspace = CreateWorkspace();
        var notifications = new HashSet<string>();
        shell.PropertyChanged += (_, args) => notifications.Add(args.PropertyName ?? "");

        navigation.ActivateSession(workspace);
        navigation.NavigateGlobal(AppGlobalPage.MultiCommand);
        navigation.SetDetailsPaneOpen(true);
        Assert(shell.IsMultiCommandVisible && !shell.IsSessionContentVisible && !shell.IsFullPageVisible,
            "Multi Command replaces the central shell with the grid");
        Assert(ReferenceEquals(shell.ActiveWorkspace, workspace) && shell.IsDetailsPaneOpen,
            "Multi Command retains the active session and right command pane");

        navigation.SwitchSession(null);
        Assert(shell.IsMultiCommandVisible && !shell.IsSessionContentVisible && shell.IsDetailsPaneOpen,
            "switching to a local tab leaves the grid and command pane open");
        navigation.SwitchSession(workspace);
        Assert(shell.IsMultiCommandVisible && !shell.IsSessionContentVisible && shell.IsDetailsPaneOpen,
            "switching back to SSH leaves the grid and command pane open");

        navigation.NavigateGlobal(AppGlobalPage.Settings);
        Assert(shell.IsFullPageVisible && !shell.IsMultiCommandVisible && !shell.IsSessionContentVisible,
            "Settings replaces the grid with its full page");
        navigation.NavigateGlobal(AppGlobalPage.MultiCommand);
        notifications.Clear();
        navigation.ActivateSession(workspace);
        Assert(shell.IsSessionContentVisible && !shell.IsMultiCommandVisible &&
               ReferenceEquals(shell.ActiveWorkspace, workspace),
            "returning to the shell restores the existing session");
        Assert(notifications.Contains(nameof(AppShellViewModel.IsSessionContentVisible)) &&
               notifications.Contains(nameof(AppShellViewModel.IsMultiCommandVisible)),
            "returning to the shell notifies both central-content bindings");
    }

    private static void InvalidEnumValuesAreRejected()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);
        var workspace = CreateWorkspace();

        AssertThrows<ArgumentOutOfRangeException>(
            () => navigation.NavigateGlobal((AppGlobalPage)999),
            "invalid global destination rejection");
        AssertThrows<ArgumentOutOfRangeException>(
            () => workspace.CurrentSection = (SessionWorkspaceSection)999,
            "invalid session section rejection");
        AssertThrows<ArgumentOutOfRangeException>(
            () => NavigationService.GetAcceleratorNumber((AppGlobalPage)999),
            "invalid accelerator destination rejection");
    }

    private static void ForgettingOnlyClearsTheActiveWorkspace()
    {
        var shell = new AppShellViewModel();
        var navigation = new NavigationService(shell);
        var active = CreateWorkspace();
        var other = new SessionWorkspaceViewModel(
            Guid.NewGuid(), "Other", "root", "other.example.test", 22);

        navigation.ActivateSession(active);
        navigation.ForgetWorkspace(other);
        Assert(ReferenceEquals(shell.ActiveWorkspace, active),
            "forgetting inactive workspace preserves active workspace");

        navigation.ForgetWorkspace(active);
        Assert(shell.ActiveWorkspace is null && !shell.HasActiveWorkspace,
            "forgetting active workspace clears it");
        Assert(shell.Mode == AppShellMode.Session,
            "caller chooses replacement after active workspace closes");
    }

    private static SessionWorkspaceViewModel CreateWorkspace() => new(
        Guid.NewGuid(),
        "Example",
        "operator",
        "example.test",
        2222);

    private static void AssertThrows<TException>(Action action, string name)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Self-test failed: {name}.");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException($"Self-test failed: {name}.");
    }
}
