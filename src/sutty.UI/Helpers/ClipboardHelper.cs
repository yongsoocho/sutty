using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace sutty.UI.Helpers;

internal static class ClipboardHelper
{
    public static async Task<bool> CopyTextAsync(
        string? text, bool allowEmpty = false, CancellationToken cancellationToken = default)
    {
        if (text is null || (!allowEmpty && text.Length == 0))
            return false;

        // Another process can briefly hold the Windows clipboard open. Retry on
        // the UI context without blocking it, and stop if this capture is reset.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SetText(text))
                return true;
            if (attempt < 3)
                await Task.Delay(40 * (attempt + 1), cancellationToken);
        }
        return false;
    }

    private sealed record CopyFeedback(object? Original);

    public static void ShowCopyFeedback(FrameworkElement source, string message, double seconds = 2)
    {
        if (!source.IsLoaded || source.XamlRoot is null)
            return;

        var original = ToolTipService.GetToolTip(source);
        if (original is ToolTip previous)
        {
            // A second copy can arrive before the first tooltip finishes closing.
            if (previous.Tag is CopyFeedback feedback) original = feedback.Original;
            previous.IsOpen = false;
        }
        var tooltip = new ToolTip
        {
            Tag = new CopyFeedback(original),
            PlacementTarget = source,
            IsHitTestVisible = false,
            Content = new TextBlock { Text = message, MaxWidth = 280, TextWrapping = TextWrapping.Wrap },
        };
        ToolTipService.SetToolTip(source, tooltip);
        void CloseFeedback(object sender, RoutedEventArgs args) => tooltip.IsOpen = false;
        source.Unloaded += CloseFeedback;
        tooltip.Closed += (_, _) =>
        {
            source.Unloaded -= CloseFeedback;
            if (ReferenceEquals(ToolTipService.GetToolTip(source), tooltip))
                ToolTipService.SetToolTip(source, original);
        };
        tooltip.IsOpen = true;
        var timer = source.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => tooltip.IsOpen = false;
        timer.Start();
    }

    /// <summary>
    /// The short bubble beside the copy-screen button. A failed copy shows nothing.
    /// </summary>
    public static void ShowScreenCopyResult(FrameworkElement source, ScreenCopyResult result)
    {
        if (result == ScreenCopyResult.Copied)
            CopyBubble.Show(source, Loc.T("현재 화면이 모두 복사되었습니다.", "The entire visible screen was copied."), TimeSpan.FromSeconds(1));
        else if (result == ScreenCopyResult.Empty)
            CopyBubble.Show(source, Loc.T("복사할 출력이 없습니다.", "There is no output to copy."), TimeSpan.FromSeconds(2));
    }

    public static bool CopyText(string? text, bool allowEmpty = false)
    {
        if (text is null || (!allowEmpty && text.Length == 0))
            return false;
        // A terminal copy that still waits for the clipboard is older than this one.
        TerminalScreenCopy.CancelPending();
        return SetText(text);
    }

    private static bool SetText(string text)
    {
        try
        {
            if (text.Length == 0)
            {
                Clipboard.Clear();
                return true;
            }

            var package = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy,
            };
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<string?> GetTextAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text))
                return null;

            return await content.GetTextAsync();
        }
        catch
        {
            return null;
        }
    }

    public static void InsertAtSelection(TextBox textBox, string value)
    {
        var start = Math.Clamp(textBox.SelectionStart, 0, textBox.Text.Length);
        var selectedLength = Math.Clamp(
            textBox.SelectionLength,
            0,
            textBox.Text.Length - start);
        textBox.Text = string.Concat(
            textBox.Text.AsSpan(0, start),
            value,
            textBox.Text.AsSpan(start + selectedLength));
        textBox.SelectionStart = start + value.Length;
        textBox.SelectionLength = 0;
    }

    public static string NormalizeTerminalPaste(string text) =>
        text.Replace("\r\n", "\r", StringComparison.Ordinal)
            .Replace('\n', '\r');
}
