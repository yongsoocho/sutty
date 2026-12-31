using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Plugins;
using sutty.UI.Helpers;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Controls;

public sealed class TtErrorCard : UserControl
{
    private readonly TtMascot _tt = new() { Error = true, Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _help = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private AssistantFailure _reason;

    public TtErrorCard()
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new StackPanel { Spacing = 5 };
        text.Children.Add(_title);
        text.Children.Add(_help);
        Grid.SetColumn(text, 1);
        row.Children.Add(_tt);
        row.Children.Add(text);
        Content = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10,12,12,12),
            BorderThickness = new Thickness(1), Child = row
        };
        Loaded += (_, _) => Refresh();
        ActualThemeChanged += (_, _) => Refresh();
    }

    public void Show(AssistantFailure reason)
    {
        _reason = reason;
        Visibility = Visibility.Visible;
        Refresh();
    }

    internal void Hide()
    {
        Visibility = Visibility.Collapsed;
        _tt.IsActive = false;
    }

    internal void Refresh()
    {
        if (Visibility != Visibility.Visible) return;
        _tt.IsActive = true;
        var card = (Border)Content;
        card.Background = ThemeResources.Brush(this, "CardBg");
        card.BorderBrush = ThemeResources.Brush(this, "CardBorder");
        _title.Foreground = ThemeResources.Brush(this, "StatusRed");
        _help.Foreground = ThemeResources.Brush(this, "TextPrimary");
        (_title.Text, _help.Text) = _reason switch
        {
            AssistantFailure.ExpiredKey => (T("API 키가 만료됐어요", "API key expired"),
                T("AI 설정에서 새 API 키를 입력한 뒤 다시 보내세요.", "Enter a new API key in AI settings, then resend your message.")),
            AssistantFailure.Unauthorized => (T("API 인증에 실패했어요", "Authentication failed"),
                T("AI 설정에서 키의 유효 기간과 모델 접근 권한을 확인하세요.", "Check the API key, its expiration and model permissions in AI settings.")),
            AssistantFailure.ContextLimit => (T("입력 토큰 한도를 초과했어요", "Input token limit exceeded"),
                T("질문이나 첨부를 줄이거나 새 대화에서 다시 보내세요.", "Shorten your message, remove attachments or start a new chat.")),
            AssistantFailure.Quota => (T("API 사용 한도에 도달했어요", "API quota exhausted"),
                T("공급자 계정의 잔액과 사용 한도를 확인하세요.", "Check your balance and usage limits with your provider.")),
            AssistantFailure.RateLimit => (T("요청이 너무 많아요", "Too many requests"),
                T("잠시 기다린 뒤 다시 보내세요.", "Wait a moment and try again.")),
            AssistantFailure.Timeout => (T("응답 시간이 초과됐어요", "Request timed out"),
                T("90초 안에 답변이 도착하지 않았습니다. 잠시 후 다시 보내세요.", "No response arrived within 90 seconds. Try again shortly.")),
            AssistantFailure.Offline => (T("서버에 연결할 수 없어요", "Server unavailable"),
                T("네트워크와 서버 주소를 확인하세요.", "Check the network and server address.")),
            AssistantFailure.Size => (T("요청이나 답변이 너무 커요", "Request or reply too large"),
                T("질문을 나누거나 첨부 크기를 줄여 주세요.", "Split the question or use smaller attachments.")),
            AssistantFailure.ContentFilter => (T("답변이 제한됐어요", "Reply restricted"),
                T("공급자의 콘텐츠 필터가 답변을 차단했습니다.", "The provider blocked this reply with its content filter.")),
            AssistantFailure.Consent => (T("전송할 수 없어요", "Request blocked"),
                T("로컬 전용 모드에서는 이 PC의 서버만 사용할 수 있습니다.", "Local-only mode requires a server on this PC.")),
            AssistantFailure.InvalidResponse => (T("응답을 읽지 못했어요", "Invalid response"),
                T("서버의 응답 형식과 모델을 확인하세요.", "Check the server response format and model.")),
            AssistantFailure.InvalidInput or AssistantFailure.IncompatibleModel =>
                (T("모델과 입력을 확인해 주세요", "Check the model and input"),
                 T("모델 ID, API 키와 첨부 지원 여부를 확인하세요.", "Check the model ID, API key and attachment support.")),
            _ => (T("티티가 답변을 받지 못했어요", "tt could not get a reply"),
                T("서버 상태를 확인하고 다시 보내세요.", "Check the server status and try again."))
        };
    }

    internal static Window Preview()
    {
        var window = new Window { Title = T("티티 · 오류 화면 미리보기", "tt · Error preview") };
        var list = new StackPanel { Padding = new Thickness(20), Spacing = 12, MaxWidth = 480 };
        var root = new ScrollViewer { Content = list, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        window.Content = root;
        ThemeManager.Apply(Setting.SettingsService.Current.Theme, root);
        root.Background = ThemeResources.Brush(root, "SidePanelBg");
        foreach (var reason in new[] { AssistantFailure.ExpiredKey, AssistantFailure.ContextLimit,
            AssistantFailure.Quota, AssistantFailure.RateLimit, AssistantFailure.Unauthorized, AssistantFailure.Offline })
        {
            var card = new TtErrorCard();
            list.Children.Add(card);
            card.Show(reason);
        }
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(680, 940));
        return window;
    }
}
