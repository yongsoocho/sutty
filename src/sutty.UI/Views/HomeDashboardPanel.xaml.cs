using sutty.Core.Models;
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using sutty.UI.Helpers;
using sutty.Setting;

namespace sutty.UI.Views;

/// <summary>Separate cards for integrated SSH connections and one-line external commands.</summary>
public sealed partial class HomeDashboardPanel : UserControl
{
    public event HomeConnectRequestedEventHandler? ConnectRequested;

    public event LocalCommandLaunchRequestedEventHandler? LocalCommandLaunchRequested;

    public HomeDashboardPanel()
    {
        InitializeComponent();
        QuickConnect.ConnectRequested += ForwardConnectAsync;
        QuickConnect.EditorChanged += UpdateEditor;
        QuickConnect.SavedWithoutConnecting += ReturnAfterEdit;
        QuickConnect.SaveEdit = info => SaveEdit?.Invoke(info) ?? Task.FromResult(false);
        OneLineConnection.LocalCommandLaunchRequested += ForwardLocalCommandLaunchAsync;
    }

    internal Func<SshConnectionInfo, Task<bool>>? SaveEdit { get; set; }
    internal event EventHandler? ReturnToHosts;

    private void UpdateEditor()
    {
        var edit = QuickConnect.IsEditing;
        FormTitle.Text = edit ? Loc.T("연결 정보 편집", "Edit connection") : Loc.T("새 연결", "New connection");
        EditBack.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        LauncherCard.Visibility = edit ? Visibility.Collapsed : Visibility.Visible;
        EditActions.Visibility = QuickConnect.CanSaveEdit ? Visibility.Visible : Visibility.Collapsed;
        EditBack.IsEnabled = SaveHost.IsEnabled = SaveAndConnect.IsEnabled = !QuickConnect.Submitting;
    }

    internal bool IsEditing => QuickConnect.IsEditing;

    internal void NewSsh()
    {
        ApplyConnectionDraft(new SshConnectionInfo
        {
            Port = SettingsService.Current.DefaultSshPort,
            KeepAliveSeconds = SettingsService.Current.DefaultKeepAliveSeconds,
        });
    }

    private void EditBack_Click(object sender, RoutedEventArgs e) => ReturnAfterEdit();

    private void ReturnAfterEdit()
    {
        NewSsh();
        ReturnToHosts?.Invoke(this, EventArgs.Empty);
    }

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await QuickConnect.SubmitConnectionAsync(saveOnly: true);

    private async void SaveAndConnect_Click(object sender, RoutedEventArgs e) =>
        await QuickConnect.SubmitConnectionAsync();

    public IntPtr OwnerWindowHandle
    {
        get => QuickConnect.OwnerWindowHandle;
        set => QuickConnect.OwnerWindowHandle = value;
    }

    public void FocusQuickConnect(Func<bool> stillCurrent) => QuickConnect.FocusHost(stillCurrent);

    public void ClearTransientSecrets() => QuickConnect.ClearTransientSecrets();

    public void ApplyConnectionDraft(SshConnectionInfo draft, bool editSaved = false)
    {
        QuickConnect.ApplyConnectionDraft(draft, editSaved);
        HomeScroll.ChangeView(null, 0, null, true);
    }

    public void RememberConnected(SshConnectionInfo info) => QuickConnect.RememberConnected(info);

    public void ApplyConnectionDefaults(bool applyPort, bool applyKeepAlive) =>
        QuickConnect.ApplyConnectionDefaults(applyPort, applyKeepAlive);

    public void RefreshRecentCommands() => OneLineConnection.RefreshRecentCommands();

    public void RefreshLanguage()
    {
        Bindings.Update();
        QuickConnect.RefreshLanguage();
        OneLineConnection.RefreshLanguage();
    }

    private async Task ForwardConnectAsync(object? sender, SshConnectionInfo info)
    {
        if (ConnectRequested is not { } callbacks)
            return;
        foreach (HomeConnectRequestedEventHandler callback in callbacks.GetInvocationList())
            await callback(this, info);
    }

    private async Task<bool> ForwardLocalCommandLaunchAsync(
        object? sender,
        LocalCommandLaunchRequest request)
    {
        if (LocalCommandLaunchRequested is not { } callbacks)
            return false;

        var launched = false;
        foreach (LocalCommandLaunchRequestedEventHandler callback in callbacks.GetInvocationList())
            launched |= await callback(this, request);
        return launched;
    }
}
