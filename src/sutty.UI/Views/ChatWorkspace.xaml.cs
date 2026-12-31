using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using sutty.Command;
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
    internal ChatEntry(ChatHeader? saved = null) => Saved = saved;
    internal ChatHeader? Saved { get; }
    internal AssistantPanel? Panel { get; set; }
    public string Title => Panel?.Topic ?? Saved?.Title ?? T("새 대화", "New chat");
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
    private ChatEntry? _draft;
    private bool _confirming;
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
        _chats.CollectionChanged += (_, _) => UpdateEmptyList();
        UpdateEmptyList();
        NewChat();
        LoadSavedChats();
    }

    private void UpdateEmptyList()
    {
        EmptyChats.Visibility = _chats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChatList.Visibility = _chats.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool IsListOpen => ListToggle.IsChecked == true;

    private void Select(ChatEntry chat)
    {
        if (chat.Panel == null)
        {
            var panel = new AssistantPanel(_capture, chat.Saved == null ? SelectedChat : null);
            try
            {
                if (chat.Saved != null) panel.RestoreChat(chat.Saved);
            }
            catch
            {
                panel.Close();
                SelectedChat?.StorageError();
                ListToggle.IsChecked = false;
                return;
            }
            chat.Panel = panel;
            panel.HeaderChanged += (_, _) =>
            {
                if (chat == _draft && panel.Topic != null)
                {
                    _draft = null;
                    _chats.Insert(0, chat);
                    if (panel == SelectedChat) ChatList.SelectedItem = chat;
                }
                chat.Refresh();
                if (panel == SelectedChat) UpdateHeader();
            };
        }
        ChatList.SelectedItem = chat == _draft ? null : chat;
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
        Select(_draft ??= new ChatEntry());
    }

    private void LoadSavedChats()
    {
        try
        {
            foreach (var header in ChatStore.List()) _chats.Add(new ChatEntry(header));
        }
        catch { SelectedChat?.StorageError(); }
    }

    internal void ClearSavedChats(bool clearKeys)
    {
        _draft?.Panel?.ResetDraft(clearKeys);
        foreach (var entry in _chats.ToArray()) entry.Panel?.Close(clearKeys);
        _chats.Clear();
        NewChat();
    }

    private void UpdateHeader()
    {
        if (SelectedChat is not { } chat) return;
        ModelName.Text = chat.HeaderTitle;
        Destination.Text = chat.Destination;
        var hasDetails = Destination.Text.Length > 0;
        Destination.Visibility = hasDetails ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(Heading, hasDetails ? ModelName.Text + "\n" + Destination.Text : ModelName.Text);
        var back = chat.IsSettingsOpen;
        ChatSettingsIcon.Glyph = back ? "\uE72B" : "\uE713";
        var action = back ? T("대화로 돌아가기", "Back to chat") : T("모델과 API 설정", "Model and API settings");
        AutomationProperties.SetName(ChatSettingsButton, action);
        ToolTipService.SetToolTip(ChatSettingsButton, action);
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
        if (ChatList.SelectedItem is not { } selected) { ListToggle.Focus(FocusState.Programmatic); return; }
        ChatList.ScrollIntoView(selected);
        (ChatList.ContainerFromItem(selected) as Control)?.Focus(FocusState.Programmatic);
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
        SelectedChat?.ToggleSettings(back: true);
    }

    internal void RefreshLanguage()
    {
        Bindings.Update();
        UpdateEmptyList();
        _draft?.Panel?.RefreshLanguage();
        foreach (var chat in _chats)
        {
            chat.Panel?.RefreshLanguage();
            chat.Refresh();
        }
        UpdateHeader();
    }

    private async void Delete(ChatEntry chat)
    {
        if (_confirming) return;
        _confirming = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                Title = T("대화를 삭제할까요?", "Delete chat?"),
                Content = T($"‘{chat.Title}’ 대화와 사진을 삭제합니다. 되돌릴 수 없습니다.",
                    $"Delete “{chat.Title}” and its images? This cannot be undone."),
                PrimaryButtonText = T("삭제", "Delete"), CloseButtonText = T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary || !_chats.Contains(chat)) return;
            ChatStore.Delete(chat.Saved?.Id ?? chat.Panel!.ChatId);
        }
        catch { ListToggle.IsChecked = false; SelectedChat?.StorageError(); return; }
        finally { _confirming = false; }
        var index = _chats.IndexOf(chat);
        if (index < 0) return;
        chat.Panel?.Close();
        _chats.RemoveAt(index);
        if (_chats.Count == 0) NewChat();
        else if (ReferenceEquals(chat.Panel, SelectedChat)) Select(_chats[Math.Min(index, _chats.Count - 1)]);
        // The list stays open, so that several chats can be deleted one after another.
        if (IsListOpen) FocusList();
    }

    internal void Close()
    {
        _draft?.Panel?.Close();
        foreach (var chat in _chats.ToArray()) chat.Panel?.Close();
        _chats.Clear();
        SelectedChat = null;
        Body.Content = null;
    }
}
