using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

/// <summary>One chat in the list. It is named after its first question.</summary>
public sealed partial class ChatEntry : INotifyPropertyChanged
{
    private readonly int _number;

    internal ChatEntry(int number, AssistantPanel panel) => (_number, Panel) = (number, panel);

    internal AssistantPanel Panel { get; }
    public string Title => Panel.Topic ?? T($"새 대화 {_number}", $"New chat {_number}");
    public string DeleteLabel => T($"'{Title}' 삭제", $"Delete '{Title}'");

    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    // The name of the list item for a screen reader.
    public override string ToString() => Title;
}

// A chat owns its draft, credentials, transcript and in-flight operation.
// Switching the shell's supporting pane never disposes an open chat.
public sealed partial class ChatWorkspace : UserControl
{
    private readonly Func<CancellationToken, Task<byte[]>> _capture;
    private readonly ObservableCollection<ChatEntry> _chats = [];
    private int _number;
    // Counts the requests to focus a question. Only the newest one may move the keyboard.
    private int _focusRequest;
    private bool _captureAvailable;

    internal AssistantPanel? SelectedChat { get; private set; }

    internal void SetCaptureAvailable(bool available)
    {
        _captureAvailable = available;
        SelectedChat?.SetCaptureAvailable(available);
    }

    internal ChatWorkspace(Func<CancellationToken, Task<byte[]>> capture)
    {
        _capture = capture;
        InitializeComponent();
        ChatList.ItemsSource = _chats;
        NewChat();
    }

    private bool IsListOpen => ListToggle.IsChecked == true;

    private void Select(ChatEntry chat)
    {
        ChatList.SelectedItem = chat;
        if (ReferenceEquals(chat.Panel, SelectedChat)) return;
        SelectedChat = chat.Panel;
        Body.Content = chat.Panel;
        chat.Panel.SetCaptureAvailable(_captureAvailable);
        UpdateHeader();
        // The first chat is made before the workspace is on screen. The window decides then
        // whether the keyboard goes to it. An open list keeps the keyboard until it closes.
        if (IsLoaded && !IsListOpen) QueueQuestionFocus();
    }

    private void QueueQuestionFocus()
    {
        if (SelectedChat is not { } chat) return;
        var request = ++_focusRequest;
        DispatcherQueue.TryEnqueue(() => chat.FocusQuestion(() =>
            request == _focusRequest && IsLoaded && !IsListOpen && ReferenceEquals(chat, SelectedChat)));
    }

    internal void FocusQuestion(Func<bool> stillCurrent)
    {
        ListToggle.IsChecked = false;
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

    internal void NewChat()
    {
        var panel = new AssistantPanel(_capture, SelectedChat);
        var chat = new ChatEntry(++_number, panel);
        panel.HeaderChanged += (_, _) =>
        {
            chat.Refresh();
            if (ReferenceEquals(panel, SelectedChat)) UpdateHeader();
        };
        // The newest chat is the first one in the list.
        _chats.Insert(0, chat);
        Select(chat);
    }

    private void UpdateHeader()
    {
        if (SelectedChat is not { } chat) return;
        ModelName.Text = chat.ModelName;
        Destination.Text = chat.Destination;
        ToolTipService.SetToolTip(Heading, ModelName.Text + "\n" + Destination.Text);
        NameListToggle();
    }

    private void NameListToggle()
    {
        var name = IsListOpen ? T("대화 목록 닫기", "Close chat list") : T("대화 목록 열기", "Open chat list");
        AutomationProperties.SetName(ListToggle, name);
        ToolTipService.SetToolTip(ListToggle, name);
    }

    private void ListToggle_Changed(object sender, RoutedEventArgs e)
    {
        ListLayer.Visibility = IsListOpen ? Visibility.Visible : Visibility.Collapsed;
        // The covered chat must not take the keyboard with Tab.
        Body.IsEnabled = !IsListOpen;
        NameListToggle();
        if (!IsListOpen) QueueQuestionFocus();
        else
        {
            CancelQuestionFocus();
            FocusList();
        }
    }

    private void FocusList()
    {
        ListLayer.UpdateLayout();
        if (ChatList.SelectedItem is not { } selected) return;
        ChatList.ScrollIntoView(selected);
        (ChatList.ContainerFromItem(selected) as Control)?.Focus(FocusState.Programmatic);
    }

    private void ListLayer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width > 480;
        ListFrame.Width = wide ? 320 : e.NewSize.Width;
        ListFrame.BorderThickness = new Thickness(0, 0, wide ? 1 : 0, 0);
    }

    private void Beside_Tapped(object sender, TappedRoutedEventArgs e) => ListToggle.IsChecked = false;

    private void ChatList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ChatEntry chat) return;
        Select(chat);
        ListToggle.IsChecked = false;
    }

    private void ChatList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) ListToggle.IsChecked = false;
        else if (e.Key == VirtualKey.Delete && (e.OriginalSource as ListViewItem)?.Content is ChatEntry chat) Delete(chat);
        else return;
        e.Handled = true;
    }

    private void DeleteChat_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChatEntry chat) Delete(chat);
    }

    private void NewChat_Click(object sender, RoutedEventArgs e)
    {
        ListToggle.IsChecked = false;
        NewChat();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        ListToggle.IsChecked = false;
        SelectedChat?.ToggleSettings();
    }

    internal void RefreshLanguage()
    {
        Bindings.Update();
        foreach (var chat in _chats)
        {
            chat.Panel.RefreshLanguage();
            chat.Refresh();
        }
        UpdateHeader();
    }

    private void Delete(ChatEntry chat)
    {
        var index = _chats.IndexOf(chat);
        if (index < 0) return;
        chat.Panel.Close();
        _chats.RemoveAt(index);
        if (_chats.Count == 0) NewChat();
        else if (ReferenceEquals(chat.Panel, SelectedChat)) Select(_chats[Math.Min(index, _chats.Count - 1)]);
        // The list stays open, so that several chats can be deleted one after another.
        if (IsListOpen) FocusList();
    }

    internal void Close()
    {
        foreach (var chat in _chats.ToArray()) chat.Panel.Close();
        _chats.Clear();
        SelectedChat = null;
        Body.Content = null;
    }
}
