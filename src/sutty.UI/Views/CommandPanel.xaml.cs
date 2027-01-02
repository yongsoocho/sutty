using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using sutty.Command;
using sutty.UI.Helpers;
using sutty.UI.ViewModels;
using sutty.UI.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace sutty.UI.Views
{
    /// <summary>
    /// 자주 쓰는 명령어 playbook (SQLite에 저장).
    /// $1, $2 자리표시자가 있으면 Run 시 값을 입력받아 치환한 뒤
    /// 호스트가 선택한 세션 또는 방송 대상에 전달한다 (RunRequested).
    /// </summary>
    public sealed partial class CommandPanel : UserControl
    {
        public Visibility HeaderVisibility { get; set; } = Visibility.Visible;

        /// <summary>Room after the search row for the side panel's close button.</summary>
        public double HeaderEndSpace
        {
            get => SearchRow.Margin.Right;
            set => SearchRow.Margin = new Thickness(0, 0, value, 8);
        }

        public void RefreshLanguage()
        {
            Bindings.Update();
            Load();
            foreach (var item in _all)
                item.RefreshLanguage();
        }

        public void SetBroadcastMode(bool enabled)
        {
            _isBroadcastMode = enabled;
            RunTargetHint.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private readonly System.Collections.Generic.List<CommandItemVm> _all = [];
        private bool _subscribed;
        private bool _isBroadcastMode;
        public ObservableCollection<CommandItemVm> Items { get; } = [];

        /// <summary>치환 완료된 최종 명령을 호스트가 정한 대상에서 실행해 달라는 신호.</summary>
        public event EventHandler<string>? RunRequested;
        public event EventHandler<BroadcastCommandSubmission>? ReviewRequested;

        public void ApproveExecution(long templateId)
        {
            if (_all.FirstOrDefault(item => item.Template.Id == templateId) is { } item)
                item.ShowParams = false;
            try { CommandStore.IncrementUsage(templateId); }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine($"Could not update command usage: {error.GetType().Name}");
            }
        }

        public CommandPanel()
        {
            InitializeComponent();
            _undoTimer.Tick += (_, _) => HideUndo();
            Load();
            Loaded += CommandPanel_Loaded;
            Unloaded += CommandPanel_Unloaded;
        }

        private void CommandPanel_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                CommandStore.Changed += CommandStore_Changed;
                _subscribed = true;
            }
            Load();
        }

        private void CommandPanel_Unloaded(object sender, RoutedEventArgs e)
        {
            // WinUI can report a removal after the panel is on screen again.
            if (!_subscribed || IsLoaded)
                return;
            HideUndo();
            CommandStore.Changed -= CommandStore_Changed;
            _subscribed = false;
        }

        private void CommandStore_Changed(object? sender, EventArgs e)
        {
            if (DispatcherQueue.HasThreadAccess)
                Load();
            else
                DispatcherQueue.TryEnqueue(Load);
        }

        private void Load()
        {
            System.Collections.Generic.IEnumerable<CommandTemplate> library;
            try { library = CommandStore.GetLibrary(Loc.IsKorean); }
            catch (Exception error) when (IsStorageError(error))
            {
                // Keep what is on screen. An unreadable store must not end the app with every session.
                System.Diagnostics.Debug.WriteLine($"Saved commands could not be read: {error.GetType().Name}");
                return;
            }
            var previous = _all.ToDictionary(item => item.Template.Id);
            _all.Clear();
            foreach (var template in library)
            {
                if (previous.TryGetValue(template.Id, out var item))
                    item.UpdateTemplate(template);
                else
                    item = new CommandItemVm(template);
                _all.Add(item);
            }
            ApplyFilter(SearchBox?.Text ?? "");
        }

        // ── 검색 ──

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                ApplyFilter(sender.Text);
        }

        private void ApplyFilter(string query)
        {
            var q = query.Trim();

            var filtered = new System.Collections.Generic.List<CommandItemVm>();
            foreach (var vm in _all)
            {
                if (q.Length == 0 ||
                    vm.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    vm.CommandText.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    filtered.Add(vm);
                }
            }

            // Preserve card/input instances when usage ordering or another view changes.
            for (var index = 0; index < filtered.Count; index++)
            {
                if (index < Items.Count && ReferenceEquals(Items[index], filtered[index])) continue;
                var previousIndex = Items.IndexOf(filtered[index]);
                if (previousIndex >= 0)
                    Items.Move(previousIndex, index);
                else
                    Items.Insert(index, filtered[index]);
            }
            while (Items.Count > filtered.Count)
                Items.RemoveAt(Items.Count - 1);

            EmptyText.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static bool IsStorageError(Exception error) => error is Microsoft.Data.Sqlite.SqliteException or
            System.IO.IOException or UnauthorizedAccessException or InvalidOperationException;

        private async System.Threading.Tasks.Task<bool> TryStoreAsync(Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                System.Diagnostics.Debug.WriteLine($"Saved commands were not changed: {error.GetType().Name}");
            }
            await new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("명령을 저장하지 못했습니다", "Saved commands were not changed"),
                Content = Loc.T("저장소 접근 권한과 디스크 상태를 확인한 뒤 다시 시도하세요. 입력한 내용은 그대로 있습니다.",
                    "Check storage permissions and disk health, then try again. What you entered is still there."),
                CloseButtonText = Loc.T("닫기", "Close"),
            }.ShowThemedInTurnAsync(() => IsLoaded, default);
            return false;
        }

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            var name = NewNameBox.Text.Trim();
            var text = NewTextBox.Text.Trim();
            if (name.Length == 0 || text.Length == 0) return;

            if (!await TryStoreAsync(() => CommandStore.Add(name, text))) return;

            NewNameBox.Text = "";
            NewTextBox.Text = "";
            AddToggle.IsChecked = false;
        }

        private void AddToggle_Changed(object sender, RoutedEventArgs e)
        {
            var open = AddToggle.IsChecked == true;
            AddForm.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (!open) return;
            AddForm.UpdateLayout();
            NewNameBox.Focus(FocusState.Programmatic);
        }

        private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(7) };
        private Action? _undo;

        private void HideUndo()
        {
            _undoTimer.Stop();
            _undo = null;
            DeletedLabel.Text = "";
            UndoBar.Visibility = Visibility.Collapsed;
        }

        private async void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (_undo is { } restore && await TryStoreAsync(restore)) HideUndo();
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not CommandItemVm vm) return;

            if (!await TryStoreAsync(() => _undo = CommandStore.DeleteWithUndo(vm.Template.Id))) return;
            DeletedLabel.Text = Loc.T($"명령 삭제됨 · {vm.Name}", $"Deleted “{vm.Name}”");
            UndoBar.Visibility = Visibility.Visible;
            _undoTimer.Stop();
            _undoTimer.Start();
        }

        private void Run_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not CommandItemVm vm) return;

            if (vm.ParamNumbers.Count > 0)
            {
                // 자리표시자가 있으면 입력칸을 펼친다 (다시 누르면 접힘)
                vm.PrepareParams();
                vm.ShowParams = !vm.ShowParams;
            }
            else
            {
                Execute(vm);
            }
        }

        private TextBox? _composingArgument;

        private void Argument_CompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) =>
            _composingArgument = sender;

        private void Argument_CompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) =>
            _composingArgument = null;

        private void Argument_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || ReferenceEquals(sender, _composingArgument) ||
                sender is not TextBox { DataContext: CommandParamVm argument }) return;
            e.Handled = true;
            if (e.KeyStatus.WasKeyDown) return;
            if (Items.FirstOrDefault(item => item.ShowParams && item.Params.Contains(argument)) is { } vm)
                Execute(vm);
        }

        private void Execute_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CommandItemVm vm)
                Execute(vm);
        }

        private async void Execute(CommandItemVm vm)
        {
            if (!vm.HasAllArguments) return;
            string command;
            if (vm.Template.Id >= 0)
                command = vm.BuildCommand();
            else if (!LinuxCommands.TryExpand(vm.Template,
                vm.Params.ToDictionary(p => p.Number, p => p.Value.Trim()), out command))
            {
                await new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = Loc.T("입력값 확인", "Check arguments"),
                    Content = vm.Template.Id == LinuxCommands.CreateVolume
                        ? Loc.T("논리 볼륨 이름, 크기(예: 10G), 볼륨 그룹을 순서대로 입력하세요. 하이픈으로 시작할 수 없습니다.",
                            "Enter the LV name, size (e.g. 10G) and volume group in order. Values cannot start with a hyphen.")
                        : Loc.T("모든 인수를 한 줄씩 입력하세요.", "Enter a single-line value for each argument."),
                    CloseButtonText = Loc.T("닫기", "Close")
                }.ShowThemedAsync();
                return;
            }
            if (vm.Template.Id == LinuxCommands.CreateVolume)
            {
                var confirmation = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = Loc.T("논리 볼륨 생성 확인", "Confirm logical volume creation"),
                    Content = Loc.T("실행하면 디스크 공간을 할당합니다. 대상과 크기를 확인하세요.",
                        "This allocates disk space. Verify the target and size.") + "\n\n" + command,
                    PrimaryButtonText = Loc.T("계속", "Continue"),
                    CloseButtonText = Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close
                };
                if (await confirmation.ShowThemedAsync() != ContentDialogResult.Primary || !IsLoaded) return;
            }
            if (_isBroadcastMode)
            {
                ReviewRequested?.Invoke(this, new BroadcastCommandSubmission(command, TemplateId: vm.Template.Id));
                return;
            }
            ApproveExecution(vm.Template.Id); // 다음에 위로 올라오게
            RunRequested?.Invoke(this, command);
        }
    }
}
