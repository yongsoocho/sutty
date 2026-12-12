using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Command;
using System;
using System.Threading;
using Windows.ApplicationModel.DataTransfer;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantWindow : Window
{
    private CancellationTokenSource? _active;
    private bool _closed;
    private AssistantProvider Selected => (AssistantProvider)Provider.SelectedIndex;

    public AssistantWindow(ElementTheme theme)
    {
        InitializeComponent();
        Root.RequestedTheme = theme;
        Title = T("Sutty · AI 도우미", "Sutty · AI Assistant");
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32(620, 760));
        Question.MaxLength = AssistantClient.MaxQuestion;
        Provider.ItemsSource = new[]
        {
            T("로컬 · Ollama", "Local · Ollama"), T("로컬 · LM Studio", "Local · LM Studio"),
            T("클라우드 · OpenAI GPT", "Cloud · OpenAI GPT"),
            T("클라우드 · Anthropic Claude", "Cloud · Anthropic Claude"),
            T("클라우드 · Google Gemini", "Cloud · Google Gemini")
        };
        Provider.SelectionChanged += (_, _) => ChangeProvider();
        Provider.SelectedIndex = 0;
        Closed += (_, _) =>
        {
            _closed = true;
            _active?.Cancel();
            Reset();
        };
    }

    private void ChangeProvider()
    {
        Model.Text = Key.Password = Answer.Text = Status.Text = "";
        Copy.IsEnabled = false;
        bool local = AssistantClient.IsLocal(Selected);
        Key.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        Send.Content = local ? T("질문 보내기", "Send question") : T("전송 검토…", "Review request…");
        Model.PlaceholderText = local ? T("실행 중인 로컬 모델 이름", "Name of a running local model")
                                     : T("사용 가능한 API 모델 ID", "Enabled API model ID");
        Notice.Text = local
            ? T("직접 실행한 로컬 서버에 연결합니다. 주소 ", "Connects to your local server at ") +
              (Selected == AssistantProvider.Ollama ? "127.0.0.1:11434" : "127.0.0.1:1234")
            : T("질문이 외부로 전송됩니다. 구독과 별도로 API 요금이 발생할 수 있습니다.",
                "Your question leaves this device. API fees may apply separately from subscriptions.");
    }

    private void Reset()
    {
        Question.Text = "";
        Provider.SelectedIndex = 0;
        ChangeProvider();
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Reset();
    private void Cancel_Click(object sender, RoutedEventArgs e) => _active?.Cancel();

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_active != null || _closed) return;
        using var pending = new CancellationTokenSource();
        _active = pending;
        Send.IsEnabled = Provider.IsEnabled = Model.IsEnabled = Key.IsEnabled = Clear.IsEnabled = false;
        Question.IsReadOnly = true;
        var provider = Selected;
        var model = Model.Text.Trim();
        var question = Question.Text;
        bool confirmed = false;
        try
        {
            if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(question) ||
                (!AssistantClient.IsLocal(provider) && string.IsNullOrWhiteSpace(Key.Password)))
                throw new AssistantException(AssistantFailure.InvalidInput);
            if (!AssistantClient.IsLocal(provider))
            {
                var prompt = new ContentDialog
                {
                    XamlRoot = Root.XamlRoot,
                    Title = T("외부 API 전송 확인", "Confirm cloud request"),
                    Content = new ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = new TextBlock
                        {
                            TextWrapping = TextWrapping.Wrap,
                            Text = $"{Provider.SelectedItem} · {model}\n\n" +
                                T("아래 질문과 인증용 API 키를 해당 공급자에 전송합니다. 비용이 발생할 수 있습니다.",
                                  "Send the question below and your API key to this provider. Charges may apply.") +
                                "\n\n" + question
                        }
                    },
                    PrimaryButtonText = T("이번만 전송", "Send once"),
                    CloseButtonText = T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close
                };
                confirmed = await prompt.ShowAsync() == ContentDialogResult.Primary;
                if (_closed || !confirmed) return;
            }

            Answer.Text = "";
            Copy.IsEnabled = false;
            Cancel.IsEnabled = true;
            Status.Text = T("답변을 기다리는 중…", "Waiting for a response…");
            var answer = await AssistantClient.Shared.AskAsync(provider, model, question,
                Key.Password, confirmed, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (_closed) return;
            Answer.Text = answer;
            Status.Text = "";
            Copy.IsEnabled = true;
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
                AssistantFailure.Size => T("질문 또는 답변이 너무 큽니다.", "Question or response is too large."),
                AssistantFailure.InvalidResponse => T("텍스트 답변을 읽을 수 없습니다.", "Unable to read a text answer."),
                _ => T("요청에 실패했습니다. 모델과 서버를 확인하세요.", "Request failed. Check the model and server.")
            };
        }
        catch (Exception)
        {
            if (!_closed) Status.Text = T("요청을 완료하지 못했습니다.", "Could not complete the request.");
        }
        finally
        {
            _active = null;
            if (!_closed)
            {
                Send.IsEnabled = Provider.IsEnabled = Model.IsEnabled = Key.IsEnabled = Clear.IsEnabled = true;
                Question.IsReadOnly = Cancel.IsEnabled = false;
            }
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(Answer.Text);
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
