using sutty.Command;
using sutty.Setting;
using sutty.UI.Controls;
using System;
using System.Threading.Tasks;

namespace sutty.UI.Services;

/// <summary>
/// DRAFT for #300 (not approved for release). Connects one terminal to inline suggestions:
/// which built-in list it uses, whether unmarked lines may be used, and, at level 2, the
/// commands learned for its scope. Created and called on the UI thread.
/// The database is read and written off that thread, and only at level 2.
/// </summary>
internal sealed class TerminalAutosuggestBinding
{
    /// <summary>
    /// Owner decision D1 of #300, in one place. True: a remote line without a prompt marker is
    /// used when the typed keys come back unchanged. False: only marked prompts are used, so a
    /// remote shell without integration shows nothing.
    /// </summary>
    internal const bool AllowEchoVerifiedLines = true;

    private readonly TerminalRendererControl _surface;
    private string _shell = string.Empty;
    private bool _echo;
    private string _nonce = string.Empty;
    private string _scope = string.Empty;
    // The learned commands last read for this scope. Kept so that a refresh does not blank them.
    private string[]? _items;
    private int _generation;

    public TerminalAutosuggestBinding(TerminalRendererControl surface)
    {
        _surface = surface;
        surface.CommandSucceeded += OnCommandSucceeded;
    }

    /// <summary>
    /// shell: "linux", "aix", "unix", "powershell" or "cmd"; empty turns suggestions off here.
    /// scope: where learned commands belong; empty means nothing is learned or recalled.
    /// </summary>
    public void SetTarget(string shell, bool echo, string? nonce, string? scope)
    {
        shell ??= string.Empty;
        nonce ??= string.Empty;
        scope = scope is { Length: > 0 and <= TerminalCommandHistoryStore.MaxScopeLength } ? scope : string.Empty;
        if (_shell == shell && _echo == echo && _nonce == nonce && _scope == scope) return;
        if (_scope != scope || _nonce != nonce) _items = null;
        (_shell, _echo, _nonce, _scope) = (shell, echo, nonce, scope);
        Refresh();
    }

    /// <summary>Call after the level setting changed or the learned commands were cleared.</summary>
    public void Refresh()
    {
        var generation = ++_generation;
        var level = _shell.Length == 0 ? 0 : Math.Clamp(SettingsService.Current.TerminalAutosuggestLevel, 0, 2);
        // The built-in list needs no database, so it is in effect at once. What was learned stays
        // as it was until the one read below returns.
        var personal = level == 2 && _scope.Length > 0 && _nonce.Length > 0;
        if (!personal) _items = null;
        Configure(level, _items);
        if (personal)
            _ = LoadAsync(generation, level, _scope);
    }

    private void Configure(int level, string[]? items, bool send = true) =>
        _surface.ConfigureAutosuggest(level, _shell, _echo && AllowEchoVerifiedLines,
            level == 2 && _scope.Length > 0 ? _nonce : string.Empty, items, send);

    private async Task LoadAsync(int generation, int level, string scope)
    {
        string[] items;
        try
        {
            items = await Task.Run(() => TerminalCommandHistoryStore.Load(scope).ToArray());
        }
        catch (Exception)
        {
            // Suggestions are optional. Without the database the built-in list stays.
            return;
        }
        // A closed terminal ignores this by itself. Only the latest request is applied.
        if (generation != _generation) return;
        _items = items;
        Configure(level, items);
    }

    private async void OnCommandSucceeded(object? sender, string command)
    {
        // Learned only at level 2, only for a known scope, and only from a shell whose
        // success reports carry this session's nonce.
        var generation = _generation;
        var scope = _scope;
        if (scope.Length == 0 || _nonce.Length == 0 ||
            SettingsService.Current.TerminalAutosuggestLevel != 2 ||
            !TerminalCommandHistoryStore.IsStorable(scope, command))
            return;
        try
        {
            await Task.Run(() => TerminalCommandHistoryStore.RecordSuccess(scope, command));
        }
        catch (Exception)
        {
            return;
        }
        // The page already offers this command: it added it to its own list when it reported it.
        // Nothing is read back and nothing is sent. The copy here only serves a page that reloads.
        if (generation != _generation) return;
        var items = new System.Collections.Generic.List<string> { command };
        foreach (var item in _items ?? [])
            if (item != command && items.Count < TerminalCommandHistoryStore.MaxPerScope) items.Add(item);
        _items = items.ToArray();
        Configure(2, _items, send: false);
    }
}
