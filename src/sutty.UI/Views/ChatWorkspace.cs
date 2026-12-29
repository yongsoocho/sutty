using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading;
using System.Threading.Tasks;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

// A chat owns its draft, credentials, transcript and in-flight operation.
// Switching the shell's supporting pane never disposes an open chat.
internal sealed class ChatWorkspace : UserControl
{
    private readonly Func<CancellationToken, Task<byte[]>> _capture;
    private readonly TabView _tabs = new()
    {
        IsAddTabButtonVisible = false,
        TabWidthMode = TabViewWidthMode.SizeToContent,
        CloseButtonOverlayMode = TabViewCloseButtonOverlayMode.Always,
        CanDragTabs = false,
        CanReorderTabs = false
    };
    private readonly ContentControl _body = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private int _number;
    // Counts the requests to focus a question. Only the newest one may move the keyboard.
    private int _focusRequest;
    private bool _captureAvailable;

    internal void SetCaptureAvailable(bool available)
    {
        _captureAvailable = available;
        SelectedChat?.SetCaptureAvailable(available);
    }

    internal ChatWorkspace(Func<CancellationToken, Task<byte[]>> capture)
    {
        _capture = capture;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_body, 1);
        layout.Children.Add(_tabs);
        layout.Children.Add(_body);
        Content = layout;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _tabs.TabCloseRequested += (_, args) => Delete(args.Tab);
        _tabs.SelectionChanged += (sender, _) =>
        {
            var chat = SelectedChat;
            _body.Content = chat;
            chat?.SetCaptureAvailable(_captureAvailable);
            // The first chat is made before the workspace is on screen. The window decides then
            // whether the keyboard goes to it.
            if (chat is null || !IsLoaded) return;
            var request = ++_focusRequest;
            DispatcherQueue.TryEnqueue(() => chat.FocusQuestion(() =>
                request == _focusRequest && IsLoaded && ReferenceEquals(chat, SelectedChat)));
        };
        NewChat();
    }

    internal void FocusQuestion(Func<bool> stillCurrent)
    {
        var request = ++_focusRequest;
        if (SelectedChat is { } chat)
            chat.FocusQuestion(() => request == _focusRequest && ReferenceEquals(chat, SelectedChat) && stillCurrent());
    }

    /// <summary>Drops a request that is still waiting, for example when the panel is hidden.</summary>
    internal void CancelQuestionFocus()
    {
        _focusRequest++;
        SelectedChat?.CancelQuestionFocus();
    }

    internal AssistantPanel? SelectedChat => (_tabs.SelectedItem as TabViewItem)?.DataContext as AssistantPanel;

    internal void NewChat()
    {
        var chat = new AssistantPanel(_capture, SelectedChat);
        _number++;
        var tab = new TabViewItem
        {
            Header = ChatTitle(_number),
            Tag = _number,
            IsClosable = true,
            DataContext = chat
        };
        _tabs.TabItems.Add(tab);
        _tabs.SelectedItem = tab;
    }

    private static string ChatTitle(int number) => T($"대화 {number}", $"Chat {number}");

    internal void RefreshLanguage()
    {
        foreach (TabViewItem tab in _tabs.TabItems)
        {
            if (tab.Tag is int number) tab.Header = ChatTitle(number);
            (tab.DataContext as AssistantPanel)?.RefreshLanguage();
        }
    }

    private void Delete(TabViewItem tab)
    {
        if (tab.DataContext is AssistantPanel panel) panel.Close();
        int index = _tabs.TabItems.IndexOf(tab);
        if (index < 0) return;
        _tabs.TabItems.RemoveAt(index);
        tab.DataContext = null;
        if (_tabs.TabItems.Count == 0) NewChat();
        else if (_tabs.SelectedIndex < 0) _tabs.SelectedIndex = Math.Min(index, _tabs.TabItems.Count - 1);
    }

    internal void Close()
    {
        foreach (TabViewItem tab in _tabs.TabItems)
            (tab.DataContext as AssistantPanel)?.Close();
        _tabs.TabItems.Clear();
        _body.Content = null;
    }
}
