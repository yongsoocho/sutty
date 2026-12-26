using System;
using System.Collections.Generic;
using System.Linq;

namespace sutty.UI.Services;

/// <summary>Retains slot identity and limits selection to eligible sessions on the current page.</summary>
internal sealed class MultiSessionSelectionState<TSession, TSlot>(
    Func<TSession, TSlot> createSlot,
    Func<TSlot, TSession?> getSession,
    Func<TSlot, bool> isSelected,
    Action<TSlot, bool> setSelected,
    Func<TSlot, bool>? isEligible = null)
    where TSession : class
    where TSlot : class
{
    public const int PageSize = 9;
    private List<TSlot> _slots = [];

    public IReadOnlyList<TSlot> AllSlots => _slots;
    public int PageIndex { get; private set; }
    public int PageCount => Math.Max(1, (_slots.Count + PageSize - 1) / PageSize);
    public int EligibleCount => CurrentPageSlots().Count(CanSelect);

    public void UpdateTabNumbers(Func<TSlot, (string Title, string Host)> label, Action<TSlot, string> setSuffix)
    {
        foreach (var group in _slots.Select((slot, index) => (slot, number: index + 1))
                     .GroupBy(item => label(item.slot)))
        {
            var duplicate = group.Count() > 1;
            foreach (var item in group)
                setSuffix(item.slot, duplicate ? $" #{item.number}" : "");
        }
    }

    public void SetSessions(IReadOnlyList<TSession> sessions)
    {
        var previous = new Dictionary<TSession, TSlot>(ReferenceEqualityComparer.Instance);
        foreach (var slot in _slots)
        {
            if (getSession(slot) is { } session)
                previous.TryAdd(session, slot);
        }

        var seen = new HashSet<TSession>(ReferenceEqualityComparer.Instance);
        var next = new List<TSlot>(sessions.Count);
        foreach (var session in sessions)
        {
            if (!seen.Add(session)) continue;
            if (!previous.TryGetValue(session, out var slot))
            {
                slot = createSlot(session);
                setSelected(slot, false);
            }
            next.Add(slot);
        }

        // Retain actual slot instances: running commands still write to those objects.
        _slots = next;
        if (PageIndex >= PageCount)
        {
            PageIndex = PageCount - 1;
            ResetSelection();
            return;
        }
        ClearUnavailableSelections();
    }

    public IReadOnlyList<TSlot?> GetPageSlots()
    {
        var result = new TSlot?[PageSize];
        var start = PageIndex * PageSize;
        for (var i = 0; i < PageSize && start + i < _slots.Count; i++)
            result[i] = _slots[start + i];
        return result;
    }

    public void MovePage(int offset)
    {
        var nextPage = Math.Clamp(PageIndex + offset, 0, PageCount - 1);
        if (nextPage == PageIndex) return;

        PageIndex = nextPage;
        ResetSelection();
    }

    public void SetSelected(TSlot slot, bool selected)
    {
        if (!_slots.Contains(slot)) return;
        setSelected(slot, selected && CurrentPageSlots().Contains(slot) && CanSelect(slot));
    }

    public void SelectEligibleOnPage()
    {
        var visible = CurrentPageSlots().ToHashSet();
        foreach (var slot in _slots)
            setSelected(slot, visible.Contains(slot) && CanSelect(slot));
    }

    public void ResetSelection()
    {
        foreach (var slot in _slots)
            setSelected(slot, false);
    }

    public List<TSlot> GetSelectedSlots() => CurrentPageSlots().Where(slot => CanSelect(slot) && isSelected(slot)).ToList();

    private IEnumerable<TSlot> CurrentPageSlots() => _slots.Skip(PageIndex * PageSize).Take(PageSize);
    private bool CanSelect(TSlot slot) => isEligible?.Invoke(slot) ?? true;

    private void ClearUnavailableSelections()
    {
        var visible = CurrentPageSlots().ToHashSet();
        foreach (var slot in _slots)
            if (!visible.Contains(slot) || !CanSelect(slot)) setSelected(slot, false);
    }
}
