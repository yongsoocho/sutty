using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Plugins;
using sutty.UI.Helpers;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace sutty.UI.Views;

public sealed partial class SessionView
{
    private async void AiAssistant_Click(object sender, RoutedEventArgs args)
    {
        if (IsDetached || sender is not Button opener) return;
        opener.IsEnabled = false;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
        CancellationTokenSource? pending = null;
        Task? active = null;
        bool closed = false;
        try
        {
            var provider = new ComboBox { Header = Loc.T("공급자", "Provider"), HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var label in new[] { "Ollama (localhost)", "LM Studio (localhost)", "OpenAI GPT (cloud)",
                         "Anthropic Claude (cloud)", "Google Gemini (cloud)" }) provider.Items.Add(label);
            provider.SelectedIndex = 0;
            var model = new TextBox { Header = Loc.T("모델 ID", "Model ID"), MaxLength = 128,
                PlaceholderText = Loc.T("실행 중인 모델 ID 입력", "Enter an available model ID") };
            var key = new PasswordBox { Header = Loc.T("API 키 (메모리 전용)", "API key (memory only)"), MaxLength = 4096 };
            var prompt = new TextBox { Header = Loc.T("질문 · 검토한 로그만 붙여넣기", "Prompt · paste only reviewed output"),
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, MaxLength = AiAssistantClient.MaxPromptChars };
            var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Loc.T(
                "AI는 서버와 연결되지 않습니다. 입력한 텍스트만 선택한 공급자로 전송합니다. 비밀번호·키·토큰·사내 정보를 넣지 마세요. 로컬 런타임도 외부 모델로 중계할 수 있으므로 설정을 확인하세요. 답변은 실행되지 않습니다.",
                "AI has no server access. Only the text you enter is sent to the selected provider. Do not include passwords, keys, tokens or internal data. Check that your local runtime does not relay to the cloud. Answers never execute.") };
            var consent = new CheckBox { Content = Loc.T("이번 질문의 외부 전송 및 API 과금에 동의", "Approve external transmission and possible API charges for this prompt"),
                IsChecked = false, Visibility = Visibility.Collapsed };
            var response = new TextBox { Header = Loc.T("답변 (검토 필요)", "Answer (review before use)"),
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 150 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var send = new Button { Content = Loc.T("질문 보내기", "Send prompt") };
            var cancel = new Button { Content = Loc.T("요청 취소", "Cancel request"), IsEnabled = false };
            var copy = new Button { Content = Loc.T("답변 복사", "Copy answer"), IsEnabled = false };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(send); row.Children.Add(cancel); row.Children.Add(copy);
            var panel = new StackPanel { Spacing = 8 };
            foreach (var control in new UIElement[] { warning, provider, model, key, prompt, consent, row, status, response })
                panel.Children.Add(control);
            var dialog = new ContentDialog
            {
                XamlRoot = opener.XamlRoot, Title = "AI Assistant",
                Content = new ScrollViewer { Content = panel, MaxHeight = 540 },
                CloseButtonText = Loc.T("닫기", "Close")
            };
            provider.SelectionChanged += (_, _) =>
            {
                key.Password = ""; consent.IsChecked = false;
                consent.Visibility = AiAssistantClient.IsCloud((AiProvider)provider.SelectedIndex) ? Visibility.Visible : Visibility.Collapsed;
                model.Text = ""; response.Text = ""; copy.IsEnabled = false;
            };
            prompt.TextChanged += (_, _) => consent.IsChecked = false;
            model.TextChanged += (_, _) => consent.IsChecked = false;
            dialog.Closing += (_, _) => { closed = true; lifetime.Cancel(); };
            cancel.Click += (_, _) => pending?.Cancel();
            copy.Click += (_, _) =>
            {
                try
                {
                    var data = new DataPackage(); data.SetText(response.Text); Clipboard.SetContent(data);
                    status.Text = Loc.T("복사됨 · 실행 전 직접 검토", "Copied · review before running");
                }
                catch { status.Text = Loc.T("클립보드 복사 실패", "Clipboard copy failed"); }
            };
            async Task SendAsync()
            {
                var selected = (AiProvider)provider.SelectedIndex;
                var approved = consent.IsChecked == true;
                if (AiAssistantClient.IsCloud(selected) && !approved)
                {
                    status.Text = Loc.T("외부 전송을 먼저 승인하세요.", "Approve external transmission first.");
                    return;
                }
                var question = prompt.Text;
                var modelId = model.Text.Trim();
                var secret = key.Password;
                consent.IsChecked = false;
                provider.IsEnabled = model.IsEnabled = key.IsEnabled = prompt.IsEnabled = consent.IsEnabled = send.IsEnabled = false;
                cancel.IsEnabled = true; copy.IsEnabled = false; response.Text = "";
                status.Text = Loc.T("응답 대기 중", "Waiting for response");
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                pending = attempt;
                try
                {
                    var result = await AiAssistantClient.AskAsync(selected, modelId, question, secret, approved, attempt.Token);
                    if (!closed && !IsDetached && !attempt.IsCancellationRequested)
                    {
                        response.Text = result; copy.IsEnabled = true;
                        status.Text = Loc.T("완료 · 답변을 직접 검토하세요.", "Complete · review the answer.");
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!closed && !IsDetached) status.Text = Loc.T("취소 또는 시간 초과", "Canceled or timed out");
                }
                catch (HttpRequestException ex)
                {
                    if (!closed && !IsDetached) status.Text = Loc.T("연결/API 오류. 공급자와 모델·키를 확인하세요.",
                        "Connection/API error. Check provider, model and key.") +
                        (ex.StatusCode is { } code ? $" (HTTP {(int)code})" : "");
                }
                catch (Exception)
                {
                    if (!closed && !IsDetached) status.Text = Loc.T("요청 또는 응답 오류. 입력과 로컬 서버를 확인하세요.",
                        "Request or response error. Check input and local server.");
                }
                finally
                {
                    pending = null;
                    if (!closed && !IsDetached)
                    {
                        provider.IsEnabled = model.IsEnabled = key.IsEnabled = prompt.IsEnabled = consent.IsEnabled = send.IsEnabled = true;
                        cancel.IsEnabled = false;
                    }
                }
            }
            send.Click += (_, _) => { if (active is null || active.IsCompleted) active = SendAsync(); };
            await dialog.ShowAsync();
            closed = true; lifetime.Cancel();
            if (active is not null) await active;
            key.Password = ""; prompt.Text = ""; response.Text = "";
        }
        catch (Exception) { /* Do not log provider requests, API keys or response bodies. */ }
        finally { if (!IsDetached) opener.IsEnabled = true; }
    }
}
