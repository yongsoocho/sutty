using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using sutty.Core.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantPanel : UserControl
{
    private readonly Func<CancellationToken, Task<byte[]>> _capture;
    private readonly Action _close;
    private readonly List<AiTurn> _history = [];
    private CancellationTokenSource? _active;
    private TaskCompletionSource<bool>? _approval;
    private byte[]? _png;
    private bool _closed;
    private AiProvider Selected => (AiProvider)Provider.SelectedIndex;

    internal AssistantPanel(Func<CancellationToken, Task<byte[]>> capture, Action close)
    {
        _capture = capture;
        _close = close;
        InitializeComponent();
        Question.MaxLength = AiAssistantClient.MaxPromptChars;
        Provider.ItemsSource = new[]
        {
            T("로컬 · Ollama", "Local · Ollama"), T("로컬 · LM Studio", "Local · LM Studio"),
            T("클라우드 · OpenAI GPT", "Cloud · OpenAI GPT"),
            T("클라우드 · Anthropic Claude", "Cloud · Anthropic Claude"),
            T("클라우드 · Google Gemini", "Cloud · Google Gemini")
        };
        Effort.ItemsSource = new[] { T("기본", "Default"), T("낮음", "Low"), T("중간", "Medium"), T("높음", "High") };
        Provider.SelectionChanged += (_, _) => ChangeProvider();
        Model.SelectionChanged += (_, _) =>
        {
            if (Model.SelectedItem is string id && Model.Text != id) Model.Text = id;
        };
        Model.RegisterPropertyChangedCallback(ComboBox.TextProperty, (_, _) => UpdateLabels());
        Effort.SelectionChanged += (_, _) => UpdateLabels();
        Provider.SelectedIndex = 0;
    }

    internal void FocusQuestion()
    {
        if (!_closed) Question.Focus(FocusState.Programmatic);
    }

    private void ChangeProvider()
    {
        string draft = Question.Text;
        ClearConversation();
        Question.Text = draft;
        Key.Password = "";
        Effort.SelectedIndex = 0;
        string[] models = Selected switch
        {
            AiProvider.OpenAi => ["gpt-5.4-mini", "gpt-5.4", "gpt-5.4-nano", "gpt-6.3-astra"],
            AiProvider.Claude => ["claude-sonnet-4-6", "claude-opus-4-6"],
            AiProvider.Gemini => ["gemini-3.8-flash", "gemini-3.7-flash"],
            AiProvider.Ollama => ["gemma3", "llama3.2-vision", "qwen3-vl"],
            _ => []
        };
        Model.ItemsSource = models;
        Model.SelectedIndex = models.Length > 0 ? 0 : -1;
        Model.Text = models.FirstOrDefault() ?? "";
        bool cloud = AiAssistantClient.IsCloud(Selected);
        Key.Visibility = cloud ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(Send, cloud ? T("전송 검토 (Ctrl+Enter)", "Review (Ctrl+Enter)") :
                                               T("전송 (Ctrl+Enter)", "Send (Ctrl+Enter)"));
        Notice.Text = cloud
            ? Provider.SelectedItem + T(" · API 요금 별도", " · API fees may apply")
            : Provider.SelectedItem + (Selected == AiProvider.Ollama ? " · 127.0.0.1:11434" : " · 127.0.0.1:1234");
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        ModelLabel.Text = Model.Text switch
        {
            "gpt-6.3-astra" => "GPT-6.3 Astra",
            "gpt-5.4-mini" => "GPT-5.4 mini",
            "gpt-5.4-nano" => "GPT-5.4 nano",
            "gpt-5.4" => "GPT-5.4",
            _ => string.IsNullOrWhiteSpace(Model.Text) ? T("모델 선택", "Choose model") : Model.Text
        };
        EffortLabel.Text = Effort.SelectedItem as string ?? "";
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        bool open = Options.Visibility != Visibility.Visible;
        Options.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateLabels();
        if (!open) FocusQuestion();
    }

    internal void Close()
    {
        _closed = true;
        _active?.Cancel();
        EndReview(false);
        Key.Password = "";
        ClearConversation();
    }

    private void ClearConversation()
    {
        _history.Clear();
        Messages.Children.Clear();
        Welcome.Visibility = Visibility.Visible;
        Question.Text = Status.Text = "";
        ClearAttachment();
    }

    private void ClearAttachment()
    {
        _png = null;
        Thumbnail.Source = null;
        Attachment.Visibility = Visibility.Collapsed;
    }

    private void SetBusy(CancellationTokenSource? operation)
    {
        _active = operation;
        if (_closed) return;
        bool ready = operation == null;
        Settings.IsEnabled = ModelPicker.IsEnabled = Provider.IsEnabled = Model.IsEnabled =
            Effort.IsEnabled = Key.IsEnabled = NewChat.IsEnabled =
            Capture.IsEnabled = Preview.IsEnabled = Remove.IsEnabled = ready;
        Question.IsReadOnly = !ready;
        Send.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        Cancel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => _close();
    private void Cancel_Click(object sender, RoutedEventArgs e) => _active?.Cancel();
    private void NewChat_Click(object sender, RoutedEventArgs e) { ClearConversation(); FocusQuestion(); }
    private void Remove_Click(object sender, RoutedEventArgs e) { ClearAttachment(); Status.Text = ""; }

    private async void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (_closed || _active != null) return;
        using var pending = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Options.Visibility = Visibility.Collapsed;
        SetBusy(pending);
        ClearAttachment();
        Status.Text = T("화면 캡처 중…", "Capturing terminal…");
        try
        {
            var png = await _capture(pending.Token);
            using var stream = new InMemoryRandomAccessStream();
            await stream.AsStreamForWrite().WriteAsync(png, pending.Token);
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            pending.Token.ThrowIfCancellationRequested();
            _png = png;
            Thumbnail.Source = bitmap;
            Attachment.Visibility = Visibility.Visible;
            Status.Text = T("terminal.png 첨부됨 · 클릭하여 민감한 정보를 확인하세요.",
                            "terminal.png attached · Click to check for sensitive information.");
            FocusQuestion();
        }
        catch (Exception error)
        {
            if (!_closed) Status.Text = error switch
            {
                InvalidDataException => T("3 MiB를 초과했습니다. 터미널 크기를 줄이세요.", "Over 3 MiB. Reduce the terminal size."),
                OperationCanceledException => T("캡처가 중단되었습니다.", "Capture stopped."),
                _ => T("SSH 또는 로컬 터미널 탭 하나를 열고 다시 시도하세요.", "Open a single SSH or local terminal tab and try again.")
            };
        }
        finally { SetBusy(null); }
    }

    private Image PreviewImage() => new() { Source = Thumbnail.Source, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_active != null || _png == null) return;
        ReviewTitle.Text = "terminal.png";
        ReviewContent.ZoomMode = ZoomMode.Enabled;
        ReviewContent.MaxZoomFactor = 8;
        ReviewContent.HorizontalScrollMode = ScrollMode.Enabled;
        ReviewContent.Content = PreviewImage();
        Approve.Visibility = Visibility.Collapsed;
        NewChat.IsEnabled = Settings.IsEnabled = false;
        Review.Visibility = Visibility.Visible;
        Back.Focus(FocusState.Programmatic);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => EndReview(false);
    private void Approve_Click(object sender, RoutedEventArgs e) => EndReview(true);

    private void EndReview(bool approved)
    {
        Review.Visibility = Visibility.Collapsed;
        ReviewContent.Content = null;
        ReviewContent.ChangeView(0, 0, 1, true);
        NewChat.IsEnabled = Settings.IsEnabled = _active == null;
        _approval?.TrySetResult(approved);
        _approval = null;
    }

    private Task<bool> ConfirmAsync(string model, string question)
    {
        var review = new StackPanel { Spacing = 10 };
        review.Children.Add(Wrapped($"{Provider.SelectedItem} · {model} · {Effort.SelectedItem}"));
        review.Children.Add(Wrapped(T("아래 대화와 첨부를 API 키로 전송합니다. 비용이 발생할 수 있습니다.",
            "Send the following conversation and attachment using your API key. Charges may apply.")));
        foreach (var turn in _history)
        {
            review.Children.Add(Wrapped(T("나 · ", "You · ") + turn.Question));
            review.Children.Add(Wrapped("AI · " + turn.Answer));
        }
        review.Children.Add(Wrapped(T("나 · ", "You · ") + question));
        if (_png != null) review.Children.Add(PreviewImage());
        _approval = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ReviewTitle.Text = T("외부 API 전송 확인", "Confirm cloud request");
        ReviewContent.ZoomMode = ZoomMode.Disabled;
        ReviewContent.HorizontalScrollMode = ScrollMode.Disabled;
        ReviewContent.Content = review;
        Approve.Visibility = Review.Visibility = Visibility.Visible;
        Back.Focus(FocusState.Programmatic);
        return _approval.Task;
    }

    private static TextBlock Wrapped(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
    };

    private void AppendTurn(string question, string model, AiReply reply)
    {
        var turn = new AiTurn(question, reply.Text);
        _history.Add(turn);
        while (_history.Count > AiAssistantClient.MaxTurns ||
               _history.Sum(t => t.Question.Length + t.Answer.Length) > AiAssistantClient.MaxHistoryChars)
            _history.RemoveAt(0);

        Welcome.Visibility = Visibility.Collapsed;
        var block = new StackPanel { Spacing = 6 };
        var prompt = Wrapped((_png != null ? "terminal.png\n" : "") + question);
        block.Children.Add(new Border
        {
            Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right, Child = prompt,
            Background = Helpers.ThemeResources.Brush(this, "CardBg")
        });
        var label = Wrapped(model);
        label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        label.FontSize = 12;
        block.Children.Add(label);
        block.Children.Add(Wrapped(reply.Text));
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var copy = new Button { Content = T("복사", "Copy"), FontSize = 12 };
        copy.Click += (_, _) => CopyAnswer(reply.Text);
        footer.Children.Add(copy);
        if (reply.InputTokens is int input && reply.OutputTokens is int output)
        {
            var usage = Wrapped(T($"입력 {input:N0} · 출력 {output:N0} 토큰", $"{input:N0} in · {output:N0} out tokens"));
            usage.FontSize = 12;
            usage.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(usage);
        }
        block.Children.Add(footer);
        Messages.Children.Add(block);
        if (Messages.Children.Count > AiAssistantClient.MaxTurns) Messages.Children.RemoveAt(0);
        block.Loaded += (_, _) => block.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
    }

    private void Submit_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Send_Click(this, new RoutedEventArgs());
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_active != null || _closed || Review.Visibility == Visibility.Visible) return;
        using var pending = new CancellationTokenSource();
        SetBusy(pending);
        try
        {
            var provider = Selected;
            string model = Model.Text.Trim();
            string question = Question.Text;
            if (string.IsNullOrWhiteSpace(question) && _png != null)
                question = T("이 터미널 화면의 오류 원인과 안전한 해결 방법을 설명해 주세요.",
                             "Explain the error in this terminal screenshot and suggest safe steps to resolve it.");
            bool cloud = AiAssistantClient.IsCloud(provider);
            if (string.IsNullOrWhiteSpace(model) || (cloud && string.IsNullOrWhiteSpace(Key.Password)))
            {
                Options.Visibility = Visibility.Visible;
                throw new AssistantException(AssistantFailure.InvalidInput);
            }
            if (string.IsNullOrWhiteSpace(question))
                throw new AssistantException(AssistantFailure.InvalidInput);
            Options.Visibility = Visibility.Collapsed;
            bool approved = cloud && await ConfirmAsync(model, question);
            if (cloud && !approved) return;
            pending.Token.ThrowIfCancellationRequested();
            Status.Text = T("답변을 기다리는 중…", "Waiting for a response…");
            var reply = await AiAssistantClient.AskAsync(provider, model, question, Key.Password, approved,
                pending.Token, (AiEffort)Effort.SelectedIndex, _history, _png);
            pending.Token.ThrowIfCancellationRequested();
            AppendTurn(question, model, reply);
            ClearAttachment();
            Question.Text = "";
            Status.Text = T($"다음 요청에 최근 대화 {_history.Count}개 포함 · 이미지 제외",
                            $"Next request includes {_history.Count} recent turns · text only");
            FocusQuestion();
        }
        catch (OperationCanceledException)
        {
            if (!_closed) Status.Text = T("취소했습니다.", "Cancelled.");
        }
        catch (AssistantException error)
        {
            if (!_closed) Status.Text = error.Failure switch
            {
                AssistantFailure.InvalidInput => T("질문, 모델 ID와 API 키를 확인하세요.", "Check the question, model ID and API key."),
                AssistantFailure.Unauthorized => T("API 인증 또는 접근 권한을 확인하세요.", "Check API credentials and permissions."),
                AssistantFailure.RateLimit => T("요청 한도에 도달했습니다.", "Request limit reached."),
                AssistantFailure.Timeout => T("90초 안에 응답하지 않았습니다.", "Request timed out after 90 seconds."),
                AssistantFailure.Offline => T("네트워크 또는 로컬 서버를 확인하세요.", "Check the network or local server."),
                AssistantFailure.Size => T("요청 또는 답변이 너무 큽니다.", "Request or response is too large."),
                AssistantFailure.InvalidResponse => T("텍스트 답변을 읽을 수 없습니다.", "Unable to read a text answer."),
                _ => T("모델 ID와 이미지·추론 강도 지원 여부를 확인하세요.", "Check the model ID and its vision and reasoning support.")
            };
        }
        catch (Exception)
        {
            if (!_closed) Status.Text = T("요청을 완료하지 못했습니다.", "Could not complete the request.");
        }
        finally { SetBusy(null); }
    }

    private void CopyAnswer(string answer)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(answer);
            if (Clipboard.SetContentWithOptions(data, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
            {
                Status.Text = T("복사했습니다.", "Copied.");
                return;
            }
        }
        catch (Exception) { }
        Status.Text = T("클립보드에 복사하지 못했습니다.", "Clipboard unavailable.");
    }
}
