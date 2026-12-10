using Microsoft.UI.Xaml;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.UI.Helpers;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class SessionView
{
    internal Func<SshConnectionInfo, CancellationToken, Task>? RecoveryRequested { get; set; }
    private SshConnectionInfo? _recoveryDraft;
    private CancellationTokenSource? _recoveryAttempt;
    internal bool IsRecoveryArmed => _recoveryDraft != null;

    private void AutomaticReconnect_Checked(object sender, RoutedEventArgs e)
    {
        if (Session is SshNetSession { CanPrepareRecovery: true } ssh)
        {
            try { _recoveryDraft = ssh.PrepareRecovery(); return; }
            catch (InvalidOperationException) { /* Lost transport while enabling. */ }
        }
        AutomaticReconnect.IsChecked = false;
    }

    private void AutomaticReconnect_Unchecked(object sender, RoutedEventArgs e) => CancelRecovery();

    private void CancelRecovery()
    {
        _recoveryAttempt?.Cancel();
        _recoveryDraft?.ClearTransientSecrets();
        _recoveryDraft = null;
    }

    private async Task RecoverLostSessionAsync()
    {
        if (_recoveryDraft is not { } draft || RecoveryRequested is not { } recover || _recoveryAttempt != null) return;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
        _recoveryAttempt = attempt;
        SetReconnectPending(true);
        try { await recover(draft, attempt.Token); }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
        catch (Exception) { ShowRecoveryStatus(Loc.T("자동 재접속 중단 · 수동 재연결 사용", "Recovery stopped · use Reconnect")); }
        finally
        {
            _recoveryAttempt = null;
            CancelRecovery();
            if (!IsDetached)
            {
                AutomaticReconnect.IsChecked = false;
                AutomaticReconnect.IsEnabled = false;
                SetReconnectPending(false);
            }
        }
    }

    internal void ShowRecoveryStatus(string message)
    {
        if (IsDetached) return;
        TitleText.Text = Session.Info.Title + " · " + message;
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(TitleText, TitleText.Text);
        AddSystemCell(message);
    }
}
