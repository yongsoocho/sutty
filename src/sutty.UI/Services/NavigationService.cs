using sutty.UI.ViewModels;
using System;
using System.ComponentModel;

namespace sutty.UI.Services;

/// <summary>
/// Coordinates shell navigation without owning TabView items, session services, or views.
/// </summary>
public sealed class NavigationService
{
    private readonly AppShellViewModel _shell;
    private SessionWorkspaceViewModel? _observedWorkspace;
    private SessionWorkspaceSection _sessionSection = SessionWorkspaceSection.Terminal;

    public NavigationService(AppShellViewModel shell)
    {
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _observedWorkspace = shell.ActiveWorkspace;
        if (_observedWorkspace is not null)
            _observedWorkspace.PropertyChanged += Workspace_PropertyChanged;
        _shell.PropertyChanged += Shell_PropertyChanged;
    }

    /// <summary>
    /// Grows whenever the visible page, the active session, or that session's tool changes.
    /// Work that finishes later compares it to tell whether the user moved on meanwhile, also
    /// when they came back to the same session.
    /// </summary>
    public long Revision { get; private set; }

    private void Shell_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(AppShellViewModel.Mode) or nameof(AppShellViewModel.GlobalPage) or
            nameof(AppShellViewModel.ActiveWorkspace)))
            return;
        Revision++;
        if (ReferenceEquals(_observedWorkspace, _shell.ActiveWorkspace)) return;
        if (_observedWorkspace is not null)
            _observedWorkspace.PropertyChanged -= Workspace_PropertyChanged;
        _observedWorkspace = _shell.ActiveWorkspace;
        if (_observedWorkspace is not null)
            _observedWorkspace.PropertyChanged += Workspace_PropertyChanged;
    }

    private void Workspace_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SessionWorkspaceViewModel.CurrentSection)) Revision++;
    }

    public AppShellViewModel Shell => _shell;

    public SessionWorkspaceSection SessionSection =>
        _shell.ActiveWorkspace?.CurrentSection ?? _sessionSection;

    /// <summary>Changes the selected shell while keeping the visible tool/page open.</summary>
    public void SwitchSession(SessionWorkspaceViewModel? workspace)
    {
        if (_shell.Mode == AppShellMode.Session)
            _sessionSection = SessionSection;
        _shell.ActiveWorkspace = workspace;
        if (_shell.Mode == AppShellMode.Session && workspace is not null)
            workspace.SelectSection(_sessionSection);
    }

    /// <summary>
    /// Follows the active split pane. Both sessions stay on screen, so neither the visible
    /// page nor the tool open in each of them changes.
    /// </summary>
    public void FocusSession(SessionWorkspaceViewModel? workspace)
    {
        // A local shell has no tool of its own. It keeps a side panel that is already open.
        if (_shell.Mode == AppShellMode.Session)
            _sessionSection = workspace?.CurrentSection ??
                (_shell.IsDetailsPaneOpen ? SessionSection : SessionWorkspaceSection.Terminal);
        _shell.ActiveWorkspace = workspace;
    }

    public void NavigateGlobal(AppGlobalPage page)
    {
        if (!Enum.IsDefined(page))
            throw new ArgumentOutOfRangeException(nameof(page));

        _shell.GlobalPage = page;
        _shell.Mode = AppShellMode.Global;
    }

    /// <summary>
    /// Shows a selected tab. Pass null for a local-terminal tab; SSH tabs pass their workspace.
    /// </summary>
    public void ActivateSession(SessionWorkspaceViewModel? workspace)
    {
        _sessionSection = workspace?.CurrentSection ?? SessionWorkspaceSection.Terminal;
        _shell.ActiveWorkspace = workspace;
        _shell.Mode = AppShellMode.Session;
    }

    public void NavigateWorkspace(
        SessionWorkspaceViewModel workspace,
        SessionWorkspaceSection section)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        workspace.SelectSection(section);
        ActivateSession(workspace);
    }

    /// <summary>
    /// Clears a closed SSH workspace only when it is still active. The caller remains
    /// responsible for selecting the replacement tab or navigating to a global page.
    /// </summary>
    public void ForgetWorkspace(SessionWorkspaceViewModel workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (ReferenceEquals(_shell.ActiveWorkspace, workspace))
            _shell.ActiveWorkspace = null;
    }

    public void SetDetailsPaneOpen(bool isOpen) => _shell.IsDetailsPaneOpen = isOpen;

    /// <summary>
    /// True while <paramref name="page"/> is the global page on screen, however it was opened.
    /// The same Alt+number then closes it instead of opening it again.
    /// </summary>
    public bool IsGlobalPageOpen(AppGlobalPage page) =>
        _shell.Mode == AppShellMode.Global && _shell.GlobalPage == page;

    /// <summary>
    /// Alt+1 to Alt+7 follow the left rail from top to bottom. Keep this list in the
    /// order of the navigation items in MainWindow.xaml.
    /// </summary>
    public static bool TryGetGlobalPageForAccelerator(
        int number,
        out AppGlobalPage page)
    {
        page = number switch
        {
            1 => AppGlobalPage.Home,
            2 => AppGlobalPage.Hosts,
            3 => AppGlobalPage.Transfers,
            4 => AppGlobalPage.Commands,
            5 => AppGlobalPage.Assistant,
            6 => AppGlobalPage.MultiCommand,
            7 => AppGlobalPage.Settings,
            _ => default,
        };
        return number is >= 1 and <= 7;
    }

    public static int GetAcceleratorNumber(AppGlobalPage page) => page switch
    {
        AppGlobalPage.Home => 1,
        AppGlobalPage.Hosts => 2,
        AppGlobalPage.Transfers => 3,
        AppGlobalPage.Commands => 4,
        AppGlobalPage.Assistant => 5,
        AppGlobalPage.MultiCommand => 6,
        AppGlobalPage.Settings => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(page)),
    };

    /// <summary>Stable selected-SSH-workspace destinations for Alt+8 and Alt+9.</summary>
    public static bool TryGetSessionSectionForAccelerator(
        int number,
        out SessionWorkspaceSection section)
    {
        section = number switch
        {
            8 => SessionWorkspaceSection.Terminal,
            9 => SessionWorkspaceSection.Files,
            _ => default,
        };
        return number is 8 or 9;
    }
}
