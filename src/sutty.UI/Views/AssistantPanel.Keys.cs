using Microsoft.UI.Xaml;
using sutty.Command;
using sutty.Core.Plugins;
using System;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantPanel
{
    private string _keyScope = "";
    private bool _settingKey;
    private bool _editedKey;
    private bool _changingModels;

    private void DisplayKey(string scope, string key, bool local)
    {
        _settingKey = true;
        try
        {
            _keyScope = scope;
            _editedKey = false;
            LocalKey.IsOn = local;
            LocalKey.IsEnabled = _active == null && scope.Length != 0;
            Key.Password = key;
        }
        finally { _settingKey = false; }
    }

    private bool CheckKeyInput(string model, string question = "", AiAttachment[]? files = null)
    {
        if (!AiAssistantClient.ContainsApiKey(Key.Password, model, question, files)) return true;
        var message = T("모델 ID, 질문, 첨부에서 API 키를 제거하세요.",
            "Remove the API key from the model ID, question or attachments.");
        if (IsSettingsOpen) ShowCatalogStatus(message, true);
        else ShowStatus(message, true);
        return false;
    }

    // Save an edit only against the scope displayed when the user typed it.
    // A refresh after an await must read the latest local value, even for the same model.
    private bool LoadKey(bool refresh = true)
    {
        if (_closed || _changingModels) return false;
        var model = (Model.Text ?? "").Trim();
        if (!CheckKeyInput(model) || !SaveKey()) return false;
        try
        {
            var scope = AssistantKeys.Scope(Selected, _server, model);
            if (scope == _keyScope && (!refresh || scope.Length == 0)) return true;
            var saved = AssistantKeys.Get(scope);
            DisplayKey(scope, saved.Key, saved.Local);
            return CheckKeyInput(model);
        }
        catch
        {
            DisplayKey("", "", false);
            KeyError();
            return false;
        }
    }

    private void KeyError()
    {
        var message = T("API 키 저장소를 확인하세요. 변경이 적용되지 않았습니다.",
            "Could not access API key storage. Check local storage.");
        if (IsSettingsOpen) ShowCatalogStatus(message, true);
        else ShowStatus(message, true);
    }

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
        // Before a model is selected, a manually entered key is for discovery only.
        if (_keyScope.Length == 0) return true;
        try
        {
            AssistantKeys.Set(_keyScope, Key.Password, LocalKey.IsOn);
            _editedKey = false;
            return true;
        }
        catch { KeyError(); return false; }
    }
}
