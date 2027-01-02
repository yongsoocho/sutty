using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using sutty.Core.Plugins;
using sutty.Setting;
using sutty.Command;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantPanel : UserControl
{
    private readonly Func<CancellationToken, Task<byte[]>> _capture;
    private readonly List<AiTurn> _history = [];
    private CancellationTokenSource? _active;
    private bool _composing;
    private bool _closed;
    private readonly AiProvider[] _providers;
    private AiProvider Selected => _providers[Math.Max(0, Provider.SelectedIndex)];
    // The vLLM server that this chat, its history and its key belong to.
    private string _server = AiAssistantClient.DefaultVllmServer;

    internal AssistantPanel(Func<CancellationToken, Task<byte[]>> capture, AssistantPanel? previous = null)
    {
        _capture = capture;
        InitializeComponent();
        Unloaded += (_, _) => SaveKey();
        Loaded += (_, _) => LoadKey();
        SizeChanged += (_, args) =>
        {
            Composer.MaxHeight = Math.Max(90, args.NewSize.Height * 0.65);
        };
        Question.MaxLength = AiAssistantClient.MaxPromptChars;
        Question.TextCompositionStarted += (_, _) => _composing = true;
        Question.TextCompositionEnded += (_, _) => _composing = false;
        _providers = [AiProvider.Ollama, AiProvider.LmStudio, AiProvider.Vllm, AiProvider.OpenAi, AiProvider.Claude, AiProvider.Gemini];
        if (AiAssistantClient.LocalOnly) _providers = [.. _providers.Where(p => !AiAssistantClient.IsCloud(p))];
        _server = previous?._server ?? AiAssistantClient.NormalizeServer(SettingsService.Current.VllmServer) ?? _server;
        Provider.ItemsSource = _providers.Select(ProviderName).ToArray();
        Provider.SelectionChanged += Provider_SelectionChanged;
        Model.SelectionChanged += (_, _) =>
        {
            if (Model.SelectedItem is not string id) return;
            if (Model.Text != id) Model.Text = id;
            if (!_changingModels) LoadKey(refresh: false);
        };
        // Wait for the edit to finish. Do not query SQLite for each typed character.
        Model.LostFocus += (_, _) => LoadKey(refresh: false);
        Model.RegisterPropertyChangedCallback(ComboBox.TextProperty, (_, _) =>
        {
            if (CheckKeyInput(Model.Text ?? "")) UpdateLevels();
        });
        Effort.SelectionChanged += (_, _) => UpdateLabels();
        Provider.SelectedIndex = previous?.Provider.SelectedIndex ?? 0;
        if (previous == null) RestoreLastModel();
        if (previous != null)
        {
            SetModels(previous._models, previous.Model.Text);
            Model.Text = previous.Model.Text;
            Effort.SelectedIndex = Math.Max(0, Array.IndexOf(_levels, previous.CurrentEffort));
        }
    }

    private Func<bool>? _focusRequest;

    private void FocusQuestion() => FocusQuestion(() => IsLoaded);

    /// <summary>
    /// Moves the keyboard to the question, now or once the panel is on screen. A request that is
    /// no longer current when the panel appears is dropped.
    /// </summary>
    internal void FocusQuestion(Func<bool> stillCurrent)
    {
        // A request that is out of date leaves a newer one in place, which may still be waiting.
        if (_closed || !stillCurrent()) return;
        CancelQuestionFocus();
        if (Options.Visibility == Visibility.Visible || Review.Visibility == Visibility.Visible) return;
        // WinUI can arrange the question before it dispatches Loaded. A question that is on
        // screen but refuses the keyboard before Loaded gets one more request then.
        if ((Question.IsLoaded || Question is { XamlRoot: not null, ActualWidth: > 0 }) &&
            (Question.Focus(FocusState.Programmatic) || Question.IsLoaded))
            return;
        _focusRequest = stillCurrent;
        Question.Loaded += Question_Ready;
    }

    internal void CancelQuestionFocus()
    {
        Question.Loaded -= Question_Ready;
        _focusRequest = null;
    }

    private void Question_Ready(object sender, RoutedEventArgs args)
    {
        var request = _focusRequest;
        CancelQuestionFocus();
        if (request is not null) FocusQuestion(request);
    }

    private AiModel[] _models = [];
    private AiEffort[] _levels = [AiEffort.Default];
    private AiEffort CurrentEffort => Effort.SelectedIndex >= 0 && Effort.SelectedIndex < _levels.Length
        ? _levels[Effort.SelectedIndex] : AiEffort.Default;

    private static string ProviderName(AiProvider provider) => provider switch
    {
        AiProvider.Ollama => T("로컬 · Ollama", "Local · Ollama"),
        AiProvider.LmStudio => T("로컬 · LM Studio", "Local · LM Studio"),
        AiProvider.Vllm => T("로컬 · vLLM", "Local · vLLM"),
        AiProvider.OpenAi => T("클라우드 · OpenAI GPT", "Cloud · OpenAI GPT"),
        AiProvider.Claude => T("클라우드 · Anthropic Claude", "Cloud · Anthropic Claude"),
        AiProvider.Gemini => T("클라우드 · Google Gemini", "Cloud · Google Gemini"),
        _ => provider.ToString(),
    };

    private void Provider_SelectionChanged(object sender, SelectionChangedEventArgs e) => ChangeProvider();

    /// <summary>Follows the display language. The conversation, the provider and its key stay.</summary>
    internal void RefreshLanguage()
    {
        Bindings.Update();
        ReplyError.Refresh();
        // Replacing the localized labels must not trigger a change of provider.
        var provider = Provider.SelectedIndex;
        var effort = Effort.SelectedIndex;
        Provider.SelectionChanged -= Provider_SelectionChanged;
        try
        {
            Provider.ItemsSource = _providers.Select(ProviderName).ToArray();
            Provider.SelectedIndex = provider;
        }
        finally { Provider.SelectionChanged += Provider_SelectionChanged; }
        Effort.ItemsSource = _levels.Select(LevelLabel).ToArray();
        Effort.SelectedIndex = effort;
        ShowProviderTexts();
        if (_showingCatalogHint) ShowCatalogStatus();
        UpdateLabels();
    }

    internal void RefreshMascot()
    {
        WelcomeMascot.Refresh();
        ReplyLogo.Refresh();
        ReplyError.Refresh();
    }

    /// <summary>The start of the first question. The workspace lists the chat under it.</summary>
    internal string? Topic { get; private set; }
    internal string HeaderTitle => string.IsNullOrWhiteSpace(Model.Text) ? _providerName : ModelLabel.Text;

    private static string? MakeTopic(string? question)
    {
        const int longest = 60;
        var words = string.Join(' ', (question ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // Whole text elements, so that a cut never splits an emoji or a combined letter.
        var text = new System.Globalization.StringInfo(words);
        return words.Length == 0 ? null
            : text.LengthInTextElements > longest ? text.SubstringByTextElements(0, longest) + "…" : words;
    }

    private string _providerName = "";
    private string _address = "";
    internal string Destination => string.IsNullOrWhiteSpace(Model.Text)
        ? _address
        : _address.Length == 0 ? _providerName : $"{_providerName} · {_address}";
    internal event EventHandler? HeaderChanged;

    private void ShowProviderTexts()
    {
        var cloud = AiAssistantClient.IsCloud(Selected);
        Key.Header = Selected == AiProvider.Vllm
            ? T("API 키 (서버가 요구할 때만)", "API key (only if your server requires one)")
            : T("API 키", "API key");
        Refresh.Content = cloud ? T("API 키로 모델 목록 가져오기", "Fetch models with API key")
                                : T("로컬 서버에서 모델 찾기", "Find models on local server");
        Question.PlaceholderText = cloud
            ? T("터미널에 대해 질문하세요\nAPI 요금이 부과될 수 있습니다.",
                "Ask about your terminal\nAPI charges may apply.")
            : T("터미널에 대해 질문하세요", "Ask about your terminal");
        _providerName = ProviderName(Selected);
        _address = Selected switch
        {
            AiProvider.Ollama => "127.0.0.1:11434",
            AiProvider.LmStudio => "127.0.0.1:1234",
            AiProvider.Vllm => new Uri(_server).Authority,
            _ => ""
        };
        HeaderChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ChangeProvider()
    {
        string draft = Question.Text;
        ClearConversation();
        Question.Text = draft;
        SaveKey();
        DisplayKey("", "", false);
        bool cloud = AiAssistantClient.IsCloud(Selected);
        bool vllm = Selected == AiProvider.Vllm;
        KeyWarning.Visibility = cloud || vllm ? Visibility.Visible : Visibility.Collapsed;
        KeyStorageHint.Visibility = LocalKey.Visibility = Key.Visibility = cloud || vllm ? Visibility.Visible : Visibility.Collapsed;
        Server.Visibility = ServerHint.Visibility = vllm ? Visibility.Visible : Visibility.Collapsed;
        Server.Text = _server;
        KeyWarning.IsExpanded = false;
        EffortHint.Visibility = cloud ? Visibility.Collapsed : Visibility.Visible;
        ShowProviderTexts();
        ShowCatalogStatus();
        var known = vllm && SettingsService.Current.VllmModel is { Length: > 0 } last ? [last] : AiModel.Presets(Selected);
        SetModels(known.Select(id => new AiModel(id, AiModel.Levels(Selected, id))).ToArray(), "");
    }

    private void Server_LostFocus(object sender, RoutedEventArgs e) => ApplyServer();

    /// <summary>Takes over the typed address. Another server gets neither the key nor the chat of this one.</summary>
    private bool ApplyServer()
    {
        if (_closed || Selected != AiProvider.Vllm) return true;
        if (AiAssistantClient.NormalizeServer(Server.Text) is not { } server)
        {
            ShowCatalogStatus(T("서버 주소를 확인하세요. 예: http://127.0.0.1:8000", "Check the server address, for example http://127.0.0.1:8000"), true);
            return false;
        }
        if (server != _server)
        {
            var model = Model.Text;
            _server = server;
            ChangeProvider();
            Model.Text = model;
            if (!LoadKey(refresh: false)) return false;
        }
        Server.Text = server;
        return true;
    }

    // The Loaded handler restores only the key matching the final model and server.
    private void RestoreLastModel()
    {
        var settings = SettingsService.Current;
        if (!Enum.TryParse<AiProvider>(settings.LastAiProvider, out var provider) ||
            Array.IndexOf(_providers, provider) < 0 || string.IsNullOrWhiteSpace(settings.LastAiModel)) return;
        Provider.SelectedIndex = Array.IndexOf(_providers, provider);
        Model.Text = settings.LastAiModel;
        UpdateLevels();
        if (Enum.TryParse<AiEffort>(settings.LastAiEffort, out var effort))
            Effort.SelectedIndex = Math.Max(0, Array.IndexOf(_levels, effort));
    }

    private void RememberModel()
    {
        var settings = SettingsService.Current;
        string model = Model.Text.Trim();
        if (!LoadKey(refresh: false) || !CheckKeyInput(model)) return;
        string provider = Selected.ToString();
        string effort = CurrentEffort.ToString();
        bool vllm = Selected == AiProvider.Vllm;
        if (model.Length == 0 && !vllm) return;
        if (settings.LastAiProvider == provider && settings.LastAiModel == model &&
            settings.LastAiEffort == effort && (!vllm || settings.VllmServer == _server)) return;
        if (vllm) (settings.VllmServer, settings.VllmModel) = (_server, model);
        if (model.Length != 0)
            (settings.LastAiProvider, settings.LastAiModel, settings.LastAiEffort) = (provider, model, effort);
        if (!SettingsService.Save().Succeeded)
            ShowStatus(T("모델 설정을 저장하지 못했습니다.", "Could not save model settings."), true);
    }

    private void SetModels(AiModel[] models, string preferred)
    {
        _changingModels = true;
        try
        {
            _models = models;
            Model.ItemsSource = models.Select(m => m.Id).ToArray();
            int index = Array.FindIndex(models, m => m.Id == preferred);
            Model.SelectedIndex = index < 0 && models.Length > 0 ? 0 : index;
            Model.Text = Model.SelectedItem as string ?? "";
            UpdateLevels();
        }
        finally { _changingModels = false; }
        LoadKey(refresh: false);
    }

    private void UpdateLevels()
    {
        var model = Model.Text?.Trim() ?? "";
        _levels = _models.FirstOrDefault(m => m.Id == model)?.Efforts ?? AiModel.Levels(Selected, model);
        Effort.ItemsSource = _levels.Select(LevelLabel).ToArray();
        Effort.SelectedIndex = 0;
        UpdateLabels();
    }

    private static string LevelLabel(AiEffort effort) => effort switch
    {
        AiEffort.None => T("끄기", "Off"),
        AiEffort.On => T("켜기", "On"),
        AiEffort.Minimal => T("최소", "Minimal"),
        AiEffort.Low => T("낮음", "Low"),
        AiEffort.Medium => T("중간", "Medium"),
        AiEffort.High => T("높음", "High"),
        AiEffort.XHigh => T("매우 높음", "Extra high"),
        AiEffort.Max => T("최대", "Max"),
        _ => T("기본", "Default")
    };

    private static string DisplayModel(string id)
    {
        if (id.StartsWith("gpt-", StringComparison.Ordinal) && id.Split('-') is [_, var version, var name] && name.Length > 0)
            return $"GPT-{version} {char.ToUpperInvariant(name[0])}{name[1..]}";
        return string.IsNullOrWhiteSpace(id) ? T("모델 선택", "Choose model") : id;
    }

    private void UpdateLabels()
    {
        ModelLabel.Text = DisplayModel(Model.Text ?? "");
        EffortLabel.Text = LevelLabel(CurrentEffort);
        EffortLabel.Visibility = _levels is [AiEffort.Default] ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(ModelPicker, string.IsNullOrWhiteSpace(Model.Text)
            ? T("모델과 추론 강도 선택", "Choose model and effort")
            : $"{Model.Text} · {EffortLabel.Text}");
        HeaderChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> ConfirmCloudAsync(AiProvider provider, string scope, CancellationToken token)
    {
        if (!AiAssistantClient.IsCloud(provider)) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("클라우드 전송 확인", "Confirm cloud request"),
            Content = Wrapped($"{Provider.SelectedItem}\n{scope}\n\n" +
                T("인증에 이 대화의 API 키를 사용합니다. 요금이 발생할 수 있습니다. 민감한 정보를 확인하세요.",
                  "Uses this chat’s API key for authentication. Charges may apply. Check for sensitive data.")),
            PrimaryButtonText = T("이번만 전송", "Send once"),
            CloseButtonText = T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary || _closed || !IsLoaded || provider != Selected)
            throw new OperationCanceledException();
        token.ThrowIfCancellationRequested();
        return true;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_closed || _active != null || !ApplyServer() || !LoadKey()) return;
        if (AiAssistantClient.IsCloud(Selected) && string.IsNullOrWhiteSpace(Key.Password))
        {
            ShowCatalogStatus(T("API 키를 입력하세요.", "Enter an API key."), true);
            return;
        }
        using var pending = new CancellationTokenSource();
        SetBusy(pending);
        ShowCatalogStatus(T("모델을 찾고 있습니다…", "Finding models…"));
        try
        {
            var provider = Selected;
            bool confirmed = await ConfirmCloudAsync(provider,
                T("모델 목록만 조회합니다. 질문, 대화와 첨부는 보내지 않습니다.",
                  "Model discovery only. No questions, history or files are sent."), pending.Token);
            if (!LoadKey()) return;
            if (AiAssistantClient.IsCloud(provider) && string.IsNullOrWhiteSpace(Key.Password))
            {
                ShowCatalogStatus(T("API 키를 입력하세요.", "Enter an API key."), true);
                return;
            }
            var results = await AiAssistantClient.ListModelsAsync(provider, Key.Password, confirmed, pending.Token, _server);
            pending.Token.ThrowIfCancellationRequested();
            if (results.Length == 0) throw new InvalidDataException();
            SetModels(results, Model.Text);
            ShowCatalogStatus(T($"모델 {results.Length}개를 가져왔습니다.", $"Found {results.Length} models."));
        }
        catch (Exception error)
        {
            if (!_closed) ShowCatalogStatus(error switch
            {
                OperationCanceledException => T("조회가 중단됐습니다.", "Lookup stopped."),
                AssistantException { Failure: AssistantFailure.Unauthorized } => T("API 키와 권한을 확인하세요.", "Check key and permissions."),
                AssistantException { Failure: AssistantFailure.Consent } => LocalOnlyText,
                _ => T("목록을 가져오지 못했습니다. 서버를 확인하거나 ID를 입력하세요.", "Check your server or type a model ID.")
            }, error is not OperationCanceledException);
        }
        finally { SetBusy(null); }
    }

    private void ModelPicker_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedRight };
        var models = new MenuFlyoutSubItem { Text = T("모델", "Model") + " · " + ModelLabel.Text };
        foreach (var choice in _models)
        {
            var item = new ToggleMenuFlyoutItem { Text = DisplayModel(choice.Id), IsChecked = choice.Id == Model.Text };
            item.Click += (_, _) => { Model.SelectedItem = choice.Id; Model.Text = choice.Id; RememberModel(); };
            models.Items.Add(item);
        }
        var other = new MenuFlyoutItem { Text = T("모델 검색 및 직접 입력…", "Discover or enter ID…") };
        other.Click += (_, _) => ShowOptions(true);
        models.Items.Add(other);
        menu.Items.Add(models);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = T("추론 강도", "Reasoning effort"), IsEnabled = false });
        foreach (var level in _levels)
        {
            var item = new ToggleMenuFlyoutItem { Text = LevelLabel(level), IsChecked = level == CurrentEffort };
            item.Click += (_, _) => { Effort.SelectedIndex = Array.IndexOf(_levels, level); RememberModel(); };
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var settings = new MenuFlyoutItem { Text = T("공급자 및 API 키…", "Provider and API key…") };
        settings.Click += (_, _) => ShowOptions(true);
        menu.Items.Add(settings);
        menu.ShowAt(ModelPicker);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => ToggleSettings();

    internal bool IsSettingsOpen => Options.Visibility == Visibility.Visible;

    internal void ToggleSettings(bool back = false)
    {
        if (_closed || Review.Visibility == Visibility.Visible) return;
        if (back && IsSettingsOpen && (_active != null ||
            (Selected == AiProvider.Vllm && AiAssistantClient.NormalizeServer(Server.Text) is null)))
        {
            Server.Text = _server;
            ShowOptions(false);
            return;
        }
        if (_active != null) return;
        bool open = !IsSettingsOpen;
        if (!open)
        {
            if (!ApplyServer() || !LoadKey(refresh: false)) return;
            RememberModel();
        }
        ShowOptions(open);
        if (open) LoadKey();
    }

    private static string LocalOnlyText => T("이 PC의 서버만 사용할 수 있습니다(SUTTY_AI_LOCAL_ONLY).",
        "Only servers on this computer can be used (SUTTY_AI_LOCAL_ONLY).");

    private void ShowOptions(bool open)
    {
        Conversation.Visibility = Composer.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Options.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        HeaderChanged?.Invoke(this, EventArgs.Empty);
        if (!open) FocusQuestion();
    }

    internal void ResetDraft(bool clearKeys)
    {
        _active?.Cancel();
        if (clearKeys) DisplayKey(_keyScope, "", false);
    }

    internal void Close() => Close(clearKeys: false);

    internal void Close(bool clearKeys)
    {
        if (!clearKeys) SaveKey();
        _closed = true;
        CancelQuestionFocus();
        _active?.Cancel();
        ClosePreview();
        Key.Password = "";
        ClearConversation();
    }

    private void Conversation_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Height < 240;
        Welcome.MaxWidth = compact ? 480 : 300;
        Welcome.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        WelcomeMascot.Width = WelcomeMascot.Height = compact ? Math.Clamp(args.NewSize.Height - 4, 32, 52) : 84;
        WelcomeMascot.Margin = compact ? new Thickness(0, 0, 16, 0) : new Thickness(0, 0, 0, 16);
        Grid.SetColumnSpan(WelcomeMascot, compact ? 1 : 2);
        Grid.SetRow(WelcomeText, compact ? 0 : 1);
        Grid.SetColumn(WelcomeText, compact ? 1 : 0);
        Grid.SetColumnSpan(WelcomeText, compact ? 1 : 2);
        WelcomeText.Spacing = compact ? 3 : 8;
        Greeting.FontSize = compact ? 14 : 16;
        Greeting.TextAlignment = SendHint.TextAlignment = PrivacyHint.TextAlignment =
            compact ? TextAlignment.Left : TextAlignment.Center;
        SendHint.Visibility = args.NewSize.Height < 50 ? Visibility.Collapsed : Visibility.Visible;
        PrivacyHint.Visibility = args.NewSize.Height < 120 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearConversation()
    {
        _history.Clear();
        Topic = null;
        ReplyLogo.IsActive = false;
        Typing.Visibility = Visibility.Collapsed;
        Messages.Children.Clear();
        Welcome.Visibility = Visibility.Visible;
        WelcomeMascot.Visibility = Welcome.Visibility;
        WelcomeMascot.Refresh();
        Question.Text = "";
        ShowStatus("");
        ClearAttachments();
    }

    private readonly List<AiAttachment> _files = [];
    private readonly Dictionary<AiAttachment, BitmapImage> _images = [];

    private void ClearAttachments()
    {
        _files.Clear();
        _images.Clear();
        Files.Children.Clear();
        Attachment.Visibility = Visibility.Collapsed;
        UpdateSend();
    }

    private void ShowStatus(string text, bool error = false)
    {
        ReplyError.Hide();
        Status.Style = (Style)Resources[error ? "StatusError" : "StatusInfo"];
        StatusIcon.Visibility = error ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = text;
    }

    private bool _showingCatalogHint;

    private void ShowCatalogStatus(string? text = null, bool error = false)
    {
        _showingCatalogHint = text is null;
        CatalogStatus.Style = (Style)Resources[error ? "StatusError" : "StatusInfo"];
        CatalogStatus.Text = text ?? (AiAssistantClient.IsCloud(Selected)
            ? T("목록 조회에는 인증 키만 사용합니다. 질문과 첨부는 보내지 않습니다.",
                "Discovery uses your key only. No messages or files are sent.")
            : T("서버를 시작한 후 목록을 가져오거나 설치한 모델 ID를 입력하세요.",
                "Start your server and fetch models or enter an installed model ID."));
    }

    private void Question_FocusChanged(object sender, RoutedEventArgs e) =>
        ComposerFrame.Style = (Style)Resources[Question.FocusState == FocusState.Unfocused ? "ComposerIdle" : "ComposerFocused"];

    private bool _captureAvailable;

    internal void SetCaptureAvailable(bool available)
    {
        _captureAvailable = available;
        Capture.IsEnabled = !_closed && _active is null && available;
    }

    private void Question_TextChanged(object sender, TextChangedEventArgs e) => UpdateSend();

    private void UpdateSend() =>
        Send.IsEnabled = _active is null && (_files.Count > 0 || !string.IsNullOrWhiteSpace(Question.Text));

    private void SetBusy(CancellationTokenSource? operation)
    {
        _active = operation;
        if (_closed) return;
        bool ready = operation == null;
        SettingsDone.IsEnabled = ready;
        Refresh.IsEnabled = ModelPicker.IsEnabled = Provider.IsEnabled = Model.IsEnabled =
            Effort.IsEnabled = Server.IsEnabled = LocalKey.IsEnabled = Key.IsEnabled = Attach.IsEnabled = Attachment.IsEnabled = ready;
        SetCaptureAvailable(_captureAvailable);
        LocalKey.IsEnabled = ready && _keyScope.Length != 0;
        Provider.IsEnabled = Server.IsEnabled = ready && Topic == null;
        Question.IsReadOnly = !ready;
        UpdateSend();
        Send.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        Cancel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _active?.Cancel();

    private async void Attach_Click(object sender, RoutedEventArgs e) => await AddFilesAsync(false);
    private async void Capture_Click(object sender, RoutedEventArgs e) => await AddFilesAsync(true);

    private async Task AddFilesAsync(bool capture)
    {
        if (_closed || _active != null || (capture && !_captureAvailable)) return;
        using var pending = new CancellationTokenSource();
        ShowOptions(false);
        SetBusy(pending);
        ShowStatus("");
        var batch = new List<AiAttachment>();
        try
        {
            if (_files.Count >= AiAttachment.MaxFiles) throw new InvalidDataException();
            if (capture)
            {
                pending.CancelAfter(TimeSpan.FromSeconds(10));
                batch.Add(new AiAttachment("terminal.png", await _capture(pending.Token)));
            }
            else
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
                picker.FileTypeFilter.Add("*");
                var picked = await picker.PickMultipleFilesAsync();
                if (picked == null || picked.Count == 0) return;
                if (_files.Count + picked.Count > AiAttachment.MaxFiles) throw new InvalidDataException();
                pending.CancelAfter(TimeSpan.FromSeconds(20));
                foreach (var file in picked)
                {
                    pending.Token.ThrowIfCancellationRequested();
                    await using var input = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                        8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    long length = input.Length;
                    if (length is <= 0 or > AiAssistantClient.MaxImageBytes) throw new InvalidDataException();
                    var bytes = new byte[(int)length];
                    await input.ReadExactlyAsync(bytes, pending.Token);
                    batch.Add(new AiAttachment(Path.GetFileName(file.Path), bytes));
                }
            }
            AiAttachment.Validate([.. _files, .. batch], Selected);
            var decoded = new Dictionary<AiAttachment, BitmapImage>();
            foreach (var file in batch.Where(f => f.IsImage))
            {
                using var source = new MemoryStream(file.Bytes.ToArray(), writable: false);
                using var stream = source.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(pending.Token);
                if ((ulong)decoder.PixelWidth * decoder.PixelHeight > 48_000_000) throw new InvalidDataException();
                stream.Seek(0);
                var bitmap = new BitmapImage();
                if (decoder.PixelWidth > 2048 && decoder.PixelWidth >= decoder.PixelHeight) bitmap.DecodePixelWidth = 2048;
                else if (decoder.PixelHeight > 2048) bitmap.DecodePixelHeight = 2048;
                await bitmap.SetSourceAsync(stream);
                decoded.Add(file, bitmap);
            }
            pending.Token.ThrowIfCancellationRequested();
            foreach (var file in batch)
            {
                if (decoded.TryGetValue(file, out var bitmap)) _images[file] = bitmap;
                _files.Add(file);
                AddChip(file);
            }
            Attachment.Visibility = Visibility.Visible;
            ShowStatus(T("첨부를 눌러 민감한 정보를 확인하세요.", "Check attachments for secrets before sending."));
            FocusQuestion();
        }
        catch (Exception error)
        {
            if (!_closed) ShowStatus(error switch
            {
                OperationCanceledException => T("첨부가 중단됐습니다.", "Attachment cancelled."),
                InvalidDataException when capture => T("캡처가 너무 큽니다. 터미널 크기나 첨부 개수를 줄이세요.", "Reduce the terminal size or number of files."),
                _ when capture => T("SSH 또는 로컬 터미널 탭을 열고 다시 시도하세요.", "Open an SSH or local terminal and retry."),
                _ => T("UTF-8 텍스트 64 KiB, PNG·JPEG·WebP 또는 클라우드 PDF만 지원합니다. 최대 6개, 각 3 MiB, 총 5 MiB입니다.",
                       "Use UTF-8 text up to 64 KiB, PNG, JPEG, WebP or cloud PDF. Limit 6 files, 3 MiB each, 5 MiB total.")
            }, error is not OperationCanceledException);
        }
        finally { SetBusy(null); }
    }

    private void AddChip(AiAttachment file)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var chip = new Border { Style = (Style)Resources["AttachmentChip"], Child = row };
        var chipButton = (Style)Resources["ChipButton"];
        var preview = new Button { Style = chipButton, Padding = new Thickness(6), MaxWidth = 155 };
        if (_images.TryGetValue(file, out var bitmap))
            preview.Content = new Image { Source = bitmap, Height = 46, MaxWidth = 114 };
        else preview.Content = new TextBlock { Text = file.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(preview, file.Name);
        ToolTipService.SetToolTip(preview, file.Name);
        preview.Click += (_, _) => PreviewFile(file);
        var remove = new Button { Style = chipButton, Content = "×", Padding = new Thickness(3), MinWidth = 26 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, T("첨부 삭제 ", "Remove ") + file.Name);
        remove.Click += (_, _) =>
        {
            _files.Remove(file);
            _images.Remove(file);
            Files.Children.Remove(chip);
            if (_files.Count == 0) { Attachment.Visibility = Visibility.Collapsed; ShowStatus(""); }
            UpdateSend();
        };
        row.Children.Add(preview);
        row.Children.Add(remove);
        Files.Children.Add(chip);
    }

    private FrameworkElement FileContent(AiAttachment file)
    {
        if (_images.TryGetValue(file, out var bitmap))
            return new Image { Source = bitmap, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        return Wrapped(file.Text ?? T($"PDF 전체 전송 · {file.Bytes.Length:N0}바이트. 원본을 확인하세요.",
                                     $"Entire PDF · {file.Bytes.Length:N0} bytes. Check the original file."));
    }

    private void PreviewFile(AiAttachment file)
    {
        if (_closed) return;
        OpenPreview(file.Name, FileContent(file));
    }

    private void OpenPreview(string name, FrameworkElement content)
    {
        ReviewTitle.Text = name;
        ReviewContent.ZoomMode = ZoomMode.Enabled;
        ReviewContent.MaxZoomFactor = 8;
        ReviewContent.HorizontalScrollMode = content is Image ? ScrollMode.Enabled : ScrollMode.Disabled;
        ReviewContent.HorizontalScrollBarVisibility = content is Image ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (content is Image image)
        {
            image.Width = Math.Max(1, ActualWidth - 32);
            image.Height = Math.Max(1, ActualHeight - 80);
            image.PointerWheelChanged += PreviewWheel;
        }
        ReviewContent.Content = content;
        Review.Visibility = Visibility.Visible;
        Back.Focus(FocusState.Programmatic);
    }

    private void PreviewWheel(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(ReviewContent);
        if (point.Properties.IsHorizontalMouseWheel) return;
        e.Handled = true;
        var zoom = Math.Clamp(ReviewContent.ZoomFactor * Math.Pow(1.2, point.Properties.MouseWheelDelta / 120d), 0.25, 8);
        var scale = zoom / ReviewContent.ZoomFactor;
        var x = point.Position.X;
        var y = point.Position.Y;
        ReviewContent.ChangeView(Math.Max(0, (ReviewContent.HorizontalOffset + x) * scale - x),
            Math.Max(0, (ReviewContent.VerticalOffset + y) * scale - y), (float)zoom, true);
    }

    private void Review_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        e.Handled = true;
        ReturnToChat();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ReturnToChat();

    private void ReturnToChat()
    {
        ClosePreview();
        FocusQuestion();
    }

    private void ClosePreview()
    {
        Review.Visibility = Visibility.Collapsed;
        ReviewContent.Content = null;
        ReviewContent.ChangeView(0, 0, 1, true);
    }

    private static TextBlock Wrapped(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
    };

    private sealed record ChatReply(string Answer, string Details)
    {
        public string CopyLabel => T("답변 복사", "Copy response");
    }

    private ContentPresenter Bubble(string template, object content) => new()
    {
        ContentTemplate = (DataTemplate)Resources[template],
        Content = content,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };

    private void ShowPending(StackPanel block, string question, long turn)
    {
        Welcome.Visibility = Attachment.Visibility = Visibility.Collapsed;
        WelcomeMascot.Visibility = Welcome.Visibility;
        WelcomeMascot.Refresh();
        Question.Text = "";
        ShowStatus("");
        foreach (var file in _files.Where(f => !f.IsImage)) block.Children.Add(SentFile(file));
        AddSavedImages(block, turn, _files.Where(f => f.IsImage).Select(f => f.Name).ToArray());
        block.Children.Add(Bubble("PromptTemplate", question));
        Typing.Visibility = Visibility.Visible;
        ReplyLogo.IsActive = true;
        block.Loaded += RevealTyping;
        Messages.Children.Add(block);
    }

    private void RevealTyping(object sender, RoutedEventArgs e)
    {
        ((FrameworkElement)sender).Loaded -= RevealTyping;
        if (Typing.Visibility == Visibility.Visible)
            Typing.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 1 });
    }

    private static void RevealAnswer(object sender, RoutedEventArgs e)
    {
        var answer = (FrameworkElement)sender;
        answer.Loaded -= RevealAnswer;
        answer.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
    }

    private void CompleteTurn(StackPanel block, string question, string model, AiReply reply, bool reveal = true)
    {
        string details = DisplayModel(model);
        if (reply.InputTokens is int input && reply.OutputTokens is int output)
            details += T($" · 입력 {input:N0} · 출력 {output:N0} 토큰", $" · {input:N0} in · {output:N0} out tokens");
        var answer = new StackPanel { Spacing = 10 };
        if (reply.Limit is { } limit)
            answer.Children.Add(Wrapped(limit == AiReplyLimit.Length
                ? T("응답이 길이 제한으로 중단되었습니다. 아래는 부분 응답입니다.",
                    "The response was truncated due to the length limit. Partial answer follows.")
                : T("콘텐츠 필터로 인해 응답이 제한되었습니다. 아래는 부분 응답입니다.",
                    "The response was restricted by the content filter. Partial answer follows.")));
        foreach (var segment in AiReplyText.Split(reply.Text))
            AddReplySegment(answer, segment);
        answer.Children.Add(Bubble("ReplyFooterTemplate", new ChatReply(reply.Text, details)));
        if (reveal) answer.Loaded += RevealAnswer;
        block.Children.Add(answer);


        if (reply.HistoryTurn(question) is { } turn) _history.Add(turn);
        while (_history.Count > AiAssistantClient.MaxTurns ||
               _history.Sum(t => t.Question.Length + t.Answer.Length) > AiAssistantClient.MaxHistoryChars)
            _history.RemoveAt(0);
    }

    private async void Question_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || e.Handled || _composing) return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown || Question.IsReadOnly) return;
        if (e.KeyStatus.IsMenuKeyDown)
            InsertLineBreak();
        else
            await SendQuestionAsync();
    }

    private void InsertLineBreak()
    {
        int start = Question.SelectionStart;
        int remaining = Question.Text.Length - Question.SelectionLength;
        if (remaining >= Question.MaxLength) return;
        Question.SelectedText = "\r";
        Question.Select(start + Question.Text.Length - remaining, 0);
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendQuestionAsync();

    private async Task SendQuestionAsync()
    {
        if (_active != null || _closed || Review.Visibility == Visibility.Visible || Options.Visibility == Visibility.Visible) return;
        if (string.IsNullOrWhiteSpace(Question.Text) && _files.Count == 0) return;
        if (!LoadKey()) return;
        string draft = Question.Text;
        StackPanel? pendingTurn = null;
        using var pending = new CancellationTokenSource();
        SetBusy(pending);
        try
        {
            var provider = Selected;
            string model = Model.Text.Trim();
            string question = draft;
            if (string.IsNullOrWhiteSpace(question) && _files.Count > 0)
                question = _files.All(f => f.Name == "terminal.png") ? T("이 터미널 화면의 오류 원인과 안전한 해결 방법을 설명해 주세요.",
                             "Explain the error in this terminal screenshot and suggest safe steps to resolve it.")
                    : T("첨부 파일을 분석하고 주요 문제와 해결 방법을 알려 주세요.", "Analyze the attachments and explain any issues and solutions.");
            bool cloud = AiAssistantClient.IsCloud(provider);
            if (string.IsNullOrWhiteSpace(model) || (cloud && string.IsNullOrWhiteSpace(Key.Password)))
            {
                ShowOptions(true);
                ShowCatalogStatus(T("모델 ID와 API 키를 확인하세요.", "Check model ID and API key."), true);
                throw new AssistantException(AssistantFailure.InvalidInput);
            }
            var files = _files.ToArray();
            if (!CheckKeyInput(model, question, files)) return;
            RememberModel();
            ReplyError.Hide();
            var history = _history.ToArray();
            var effort = CurrentEffort;
            var header = new ChatHeader(ChatId, Topic ?? MakeTopic(question)!, provider, _server);
            var first = Topic == null;
            long turn;
            var revision = ChatStore.Revision;
            try { turn = await Task.Run(() => ChatStore.Append(header, first, question, model, files, revision)); }
            catch (OperationCanceledException) { throw; }
            catch { if (!_closed) StorageError(); return; }
            if (_closed || revision != ChatStore.Revision) return;
            Topic = header.Title;
            HeaderChanged?.Invoke(this, EventArgs.Empty);
            pendingTurn = new StackPanel { Spacing = 10 };
            ShowPending(pendingTurn, question, turn);
            pending.Token.ThrowIfCancellationRequested();
            if (!LoadKey() || !CheckKeyInput(model, question, files)) return;
            if (cloud && string.IsNullOrWhiteSpace(Key.Password))
            {
                ShowStatus(T("API 키를 입력하세요.", "Enter an API key."), true);
                return;
            }
            var reply = await AiAssistantClient.AskAsync(provider, model, question, Key.Password,
                cloudConfirmed: cloud, pending.Token, effort, history, files, _server);
            pending.Token.ThrowIfCancellationRequested();
            bool saved = true;
            try { await Task.Run(() => ChatStore.Answer(turn, reply)); }
            catch { saved = false; }
            if (_closed) return;
            CompleteTurn(pendingTurn, question, model, reply);
            pendingTurn = null;
            ClearAttachments();
            ShowStatus(T($"다음 요청에 최근 대화 {_history.Count}개 포함 · 첨부 제외",
                         $"Next request includes {_history.Count} recent turns · text only"));
            if (!saved) StorageError();
        }
        catch (OperationCanceledException)
        {
            if (!_closed) ShowStatus(T("취소했습니다.", "Cancelled."));
        }
        catch (AssistantException error)
        {
            if (!_closed) ReplyError.Show(error.Failure);
        }
        catch (Exception)
        {
            if (!_closed) ReplyError.Show(AssistantFailure.Server);
        }
        finally
        {
            ReplyLogo.IsActive = false;
            Typing.Visibility = Visibility.Collapsed;
            if (!_closed && pendingTurn != null)
            {
                pendingTurn.Children.Add(Wrapped(T("저장된 답변 없음", "No saved reply")));
                if (_files.Count > 0) Attachment.Visibility = Visibility.Visible;
                Question.Text = draft;
                Question.Select(draft.Length, 0);
            }
            SetBusy(null);
            FocusQuestion();
        }
    }

    private async void CopyAnswer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ChatReply reply, Content: FontIcon icon }) await CopyAsync(reply.Answer, icon);
    }

    private async Task CopyAsync(string text, FontIcon icon)
    {
        if (_closed) return;
        try
        {
            var data = new DataPackage();
            data.SetText(text);
            if (Clipboard.SetContentWithOptions(data, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
            {
                if (icon.Glyph == "\uE73E") return;
                icon.Glyph = "\uE73E";
                await Task.Delay(1500);
                icon.Glyph = "\uE8C8";
                return;
            }
        }
        catch (Exception) { }
        ShowStatus(T("클립보드에 복사하지 못했습니다.", "Clipboard unavailable."), true);
    }
}
