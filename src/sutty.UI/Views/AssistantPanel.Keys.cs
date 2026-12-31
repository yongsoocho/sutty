using Microsoft.UI.Xaml;
using sutty.Command;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantPanel
{
    private string _keyScope = "";
    private bool _settingKey;
    private bool _editedKey;

    internal void LoadKey()
    {
        if (_closed || _editedKey) return;
        _settingKey = true;
        try
        {
            _keyScope = AssistantKeys.Scope(Selected, _server);
            var saved = AssistantKeys.Get(_keyScope);
            LocalKey.IsOn = saved.Local;
            Key.Password = saved.Key;
        }
        catch
        {
            LocalKey.IsOn = false;
            Key.Password = "";
            KeyError();
        }
        finally { _settingKey = false; }
    }

    private void KeyError() => ShowCatalogStatus(T("API 키 저장소를 확인하세요. 변경이 적용되지 않았습니다.",
        "Could not update API key storage. Check local storage."), true);

    private void Key_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingKey && !_closed) _editedKey = true;
    }

    private void Key_LostFocus(object sender, RoutedEventArgs e) => SaveKey();

    private void LocalKey_Toggled(object sender, RoutedEventArgs e)
    {
        if (_settingKey || _closed || _keyScope.Length == 0) return;
        _editedKey = true;
        if (!SaveKey())
        {
            _settingKey = true;
            LocalKey.IsOn = !LocalKey.IsOn;
            _settingKey = false;
        }
    }

    private bool SaveKey()
    {
        if (!_editedKey || _closed) return true;
        try
        {
            AssistantKeys.Set(_keyScope, Key.Password, LocalKey.IsOn);
            _editedKey = false;
            return true;
        }
        catch { KeyError(); return false; }
    }
}
