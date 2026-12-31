using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Sessions;
using sutty.Core.Terminal;
using sutty.UI.Services;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace sutty.UI.Views
{
    /// <summary>Fixed nine-card display with selection scoped to the current page.</summary>
    public sealed partial class MultiSessionGrid : UserControl
    {
        private const int SlotCount = MultiSessionSelectionState<FrameworkElement, MultiSlotVm>.PageSize;
        private bool _watchSessionStates;
        private readonly MultiSessionSelectionState<FrameworkElement, MultiSlotVm> _selection = new(
            view => new MultiSlotVm
            {
                View = view as SessionView,
                LocalView = view as LocalTerminalView,
            },
            slot => slot.SessionKey as FrameworkElement,
            slot => slot.IsSelected,
            (slot, selected) => slot.IsSelected = selected,
            slot => slot.CanBroadcast);

        /// <summary>The current nine cards, including non-selectable placeholders.</summary>
        public IReadOnlyList<MultiSlotVm> Slots { get; private set; } = [];

        public MultiSessionGrid()
        {
            InitializeComponent();
            Loaded += Grid_Loaded;
            Unloaded += Grid_Unloaded;
            CellsScrollViewer.LayoutUpdated += Cells_LayoutUpdated;
            ShowPage();
        }

        private void UpdateTabNumbers() => _selection.UpdateTabNumbers(
            slot => (slot.Title, slot.HostText), (slot, suffix) => slot.TabSuffix = suffix);

        public void RefreshLanguage()
        {
            Bindings.Update();
            UpdateTabNumbers();
            foreach (var slot in _selection.AllSlots)
                slot.RefreshSessionDetails();
            // Rebind the one-time empty labels inside the template without changing targets or results.
            CellsRepeater.ItemsSource = Slots.ToArray();
            UpdateSummary();
        }

        /// <summary>Start a new Multi visit with no targets while retaining per-session results.</summary>
        public void ResetSelection()
        {
            _selection.ResetSelection();
            UpdateSummary();
        }

        private void Cells_LayoutUpdated(object? sender, object e)
        {
            // Viewport dimensions already exclude the ScrollViewer's actual chrome.
            // Fixed cell coordinates never drop a column at fractional widths or DPI.
            var geometry = MultiSessionGridGeometry.FromViewport(
                CellsScrollViewer.ViewportWidth, CellsScrollViewer.ViewportHeight);
            if (CellsRepeater.Width != geometry.Width) CellsRepeater.Width = geometry.Width;
            if (CellsRepeater.Height != geometry.Height) CellsRepeater.Height = geometry.Height;
        }

        /// <summary>Refresh cards while retaining the slot objects held by running broadcasts.</summary>
        public void SetSessions(IReadOnlyList<FrameworkElement> views)
        {
            foreach (var slot in _selection.AllSlots)
            {
                slot.PropertyChanged -= Slot_PropertyChanged;
                UnwatchSessionState(slot);
            }

            _selection.SetSessions(views.Where(view => view is SessionView or LocalTerminalView).ToArray());
            UpdateTabNumbers();

            foreach (var slot in _selection.AllSlots)
            {
                slot.RefreshSessionDetails();
                slot.PropertyChanged += Slot_PropertyChanged;
                if (_watchSessionStates) WatchSessionState(slot);
            }
            ShowPage();
        }

        private void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            if (_watchSessionStates) return;
            _watchSessionStates = true;
            UpdateTabNumbers();
            foreach (var slot in _selection.AllSlots)
            {
                WatchSessionState(slot);
                slot.RefreshSessionDetails();
            }
        }

        private void Grid_Unloaded(object sender, RoutedEventArgs e)
        {
            _watchSessionStates = false;
            foreach (var slot in _selection.AllSlots)
                UnwatchSessionState(slot);
        }

        private void WatchSessionState(MultiSlotVm slot)
        {
            if (slot.View is { } ssh)
                ssh.Session.StateChanged += Session_StateChanged;
            if (slot.LocalView is { } local)
                local.Terminal.TerminalStateChanged += Terminal_StateChanged;
        }

        private void UnwatchSessionState(MultiSlotVm slot)
        {
            if (slot.View is { } ssh)
                ssh.Session.StateChanged -= Session_StateChanged;
            if (slot.LocalView is { } local)
                local.Terminal.TerminalStateChanged -= Terminal_StateChanged;
        }

        private void Session_StateChanged(object? sender, SessionState state) => RefreshSessionStates();

        private void Terminal_StateChanged(object? sender, TerminalState state) => RefreshSessionStates();

        private void RefreshSessionStates() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_watchSessionStates) return;
            UpdateTabNumbers();
            foreach (var slot in _selection.AllSlots)
                slot.RefreshSessionDetails();
        });

        private void ShowPage()
        {
            var page = _selection.GetPageSlots();
            var next = new MultiSlotVm[SlotCount];
            for (var index = 0; index < SlotCount; index++)
            {
                var shown = index < Slots.Count ? Slots[index] : null;
                next[index] = page[index] ?? (shown is { HasSession: false } ? shown : new MultiSlotVm());
            }
            if (!next.SequenceEqual(Slots))
            {
                // With a non-virtualizing layout the repeater keeps the old cards when single
                // items are replaced. Only a new source builds the cards again.
                Slots = next;
                CellsRepeater.ItemsSource = next;
            }
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            var total = _selection.AllSlots.Count;
            var selected = _selection.GetSelectedSlots().Count;
            var available = _selection.EligibleCount;
            CountText.Text = Helpers.Loc.T(
                $"현재 페이지 {selected} / {available}개 선택 · 열린 탭 {total}개",
                $"{selected} / {available} selected on this page · {total} open {(total == 1 ? "tab" : "tabs")}");
            var localCount = Slots.Count(slot => slot.LocalView is not null && slot.CanBroadcast);
            var sshCount = Slots.Count(slot => slot.View is not null && slot.CanBroadcast);
            var excludedCount = Slots.Count(slot => slot.HasSession && !slot.CanBroadcast);
            var notices = new List<string>();
            if (sshCount > 0)
                notices.Add(Helpers.Loc.T($"SSH 실행 {sshCount}개", $"SSH exec: {sshCount}"));
            if (localCount > 0)
                notices.Add(Helpers.Loc.T($"터미널 입력 {localCount}개 (별도 승인 필요)", $"Terminal input: {localCount} (separate approval required)"));
            if (excludedCount > 0)
                notices.Add(Helpers.Loc.T($"선택 불가 {excludedCount}개", $"Unavailable: {excludedCount}"));
            if (_selection.PageCount > 1)
                notices.Add(Helpers.Loc.T("페이지를 바꾸면 선택이 해제됩니다.", "Changing pages clears the selection."));
            SelectionNoticeText.Text = string.Join(" · ", notices);
            PageText.Text = Helpers.Loc.T(
                $"{_selection.PageIndex + 1} / {_selection.PageCount} 페이지",
                $"Page {_selection.PageIndex + 1} / {_selection.PageCount}");
            PreviousPageButton.IsEnabled = _selection.PageIndex > 0;
            NextPageButton.IsEnabled = _selection.PageIndex + 1 < _selection.PageCount;
            PaginationControls.Visibility = _selection.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
            SelectPageButton.IsEnabled = selected < available;
            ClearSelectionButton.IsEnabled = _selection.AllSlots.Any(slot => slot.IsSelected);
        }

        private void Slot_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MultiSlotVm.IsSelected) or nameof(MultiSlotVm.CanBroadcast))
                UpdateSummary();
        }

        private void SelectPage_Click(object sender, RoutedEventArgs e)
        {
            UpdateTabNumbers();
            foreach (var slot in _selection.AllSlots) slot.RefreshSessionDetails();
            _selection.SelectEligibleOnPage();
            UpdateSummary();
        }

        private void SessionSelection_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox { Tag: MultiSlotVm slot } checkBox) return;
            _selection.SetSelected(slot, checkBox.IsChecked == true);
            // A disconnect can occur between pointer input and the setter. Keep the
            // checkbox consistent with the accepted model state even when rejected.
            checkBox.IsChecked = slot.IsSelected;
            UpdateSummary();
        }

        private void ClearSelection_Click(object sender, RoutedEventArgs e) => ResetSelection();

        private void PreviousPage_Click(object sender, RoutedEventArgs e)
        {
            _selection.MovePage(-1);
            ShowPage();
            CellsScrollViewer.ChangeView(0, 0, null, true);
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            _selection.MovePage(1);
            ShowPage();
            CellsScrollViewer.ChangeView(0, 0, null, true);
        }

        /// <summary>Snapshot checked, eligible targets from the current page.</summary>
        public List<MultiSlotVm> GetTargetSlots() => _selection.GetSelectedSlots();
    }
}
