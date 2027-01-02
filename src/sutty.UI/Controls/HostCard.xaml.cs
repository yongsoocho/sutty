using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.UI.ViewModels;
using System;

namespace sutty.UI.Controls;

public sealed partial class HostCard : UserControl
{
    public static readonly DependencyProperty HostProperty =
        DependencyProperty.Register(
            nameof(Host),
            typeof(HostInfoModel),
            typeof(HostCard),
            new PropertyMetadata(null, OnHostChanged));

    public HostInfoModel Host
    {
        get => (HostInfoModel)GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    /// <summary>Full-width row with the user, port, group and environment.</summary>
    public bool IsRow
    {
        get => _isRow;
        set
        {
            if (_isRow == value) return;
            _isRow = value;
            UpdateVisuals();
        }
    }

    private bool _isRow;

    /// <summary>A card keeps room for one line of tags because another card of its section has tags.</summary>
    public bool ReserveTagLine
    {
        get => _reserveTagLine;
        set
        {
            if (_reserveTagLine == value) return;
            _reserveTagLine = value;
            UpdateVisuals();
        }
    }

    private bool _reserveTagLine;

    public HostCard()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => UpdateVisuals();
    }

    public event EventHandler<HostInfoModel>? OrganizeRequested;
    public event EventHandler<HostInfoModel>? RouteRequested;
    public event EventHandler<HostInfoModel>? EditRequested;
    public event EventHandler<HostInfoModel>? Clicked;
    public event EventHandler<HostInfoModel>? PrimaryActionRequested;
    public event EventHandler<HostInfoModel>? DeleteRequested;
    public event EventHandler<HostInfoModel>? DuplicateRequested;
    public event EventHandler<HostInfoModel>? AuthenticationAliasRequested;

    public void RefreshLanguage() => UpdateVisuals();

    private static void OnHostChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not HostCard card) return;
        // The list reuses cards. Without this, a card keeps the name and address of the host it
        // showed first while its click and delete already act on the new one.
        if (card.HostMenu?.IsOpen == true) card.HostMenu.Hide();
        card.Bindings.Update();
        card.UpdateVisuals();
    }

    private void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (Host is not null)
            Clicked?.Invoke(this, Host);
    }

    private void ActionButton_Tapped(object sender, TappedRoutedEventArgs e)
        => e.Handled = true;

    private void MenuButton_Click(object sender, RoutedEventArgs e) => HostMenu.ShowAt(MenuButton);

    private void ConnectMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is { IsSavedProfile: true }) Clicked?.Invoke(this, Host);
    }

    private void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (Host is not null)
            PrimaryActionRequested?.Invoke(this, Host);
    }

    private void DeleteMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is not null)
            DeleteRequested?.Invoke(this, Host);
    }

    private void RouteMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is { IsSavedProfile: true, IsExternalCommand: false, IsTelnet: false }) RouteRequested?.Invoke(this, Host);
    }

    private void EditMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is { IsSavedProfile: true, IsExternalCommand: false }) EditRequested?.Invoke(this, Host);
    }

    private void OrganizeMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is { IsSavedProfile: true, IsExternalCommand: false }) OrganizeRequested?.Invoke(this, Host);
    }

    private void DuplicateMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is not null) DuplicateRequested?.Invoke(this, Host);
    }

    private void AuthenticationAliasMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (Host is not null) AuthenticationAliasRequested?.Invoke(this, Host);
    }

    private void UpdateVisuals()
    {
        if (PrimaryActionIcon is null || PrimaryActionButton is null || Host is null) return;

        AliasText.FontSize = _isRow ? 13.5 : 12.5;
        ConnectionText.FontSize = _isRow ? 12 : 11;
        DetailText.FontSize = _isRow ? 11 : 10;
        TagArea.OneLine = !_isRow;
        TagArea.Visibility = Host.HasTags || !_isRow && _reserveTagLine ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(TagList, Host.HasTags ? string.Join(", ", Host.Tags) : null);
        ConnectionText.Text = Host.FullConnectionLabel;
        ToolTipService.SetToolTip(ConnectionText, Host.FullConnectionLabel);
        ToolTipService.SetToolTip(DetailText, Host.DetailLabel);
        DetailText.Text = _isRow ? Host.DetailLabel : Host.LastConnectedText;

        // A reused card, or one from before a theme change, does not keep the color of a pointer that is gone.
        CardRoot.Background = Helpers.ThemeResources.Brush(this, "CardBg");
        var hasSavedProfile = !string.IsNullOrWhiteSpace(Host.ProfileId);
        PrimaryActionIcon.Glyph = Host.IsPinned ? "\uE735" : "\uE734";
        PrimaryActionIcon.Foreground = Helpers.ThemeResources.Brush(
            this,
            Host.IsPinned ? "AccentTeal" : "TextFaint");

        var actionLabel = hasSavedProfile
            ? Host.IsPinned
                ? Helpers.Loc.T("즐겨찾기에서 제거", "Remove from favorites")
                : Helpers.Loc.T("즐겨찾기에 추가", "Add to favorites")
            : Helpers.Loc.T("즐겨찾기에 추가", "Add to favorites");
        var targetLabel = $"{actionLabel}: {Host.Alias} ({Host.Hostname})";
        ToolTipService.SetToolTip(PrimaryActionButton, targetLabel);
        AutomationProperties.SetName(PrimaryActionButton, targetLabel);

        var saved = Host.IsSavedProfile && hasSavedProfile;
        var editable = saved && !Host.IsExternalCommand;
        MenuButton.Visibility = DeleteMenuItem.Visibility = saved || Host.IsHistoryEntry ? Visibility.Visible : Visibility.Collapsed;
        var menuLabel = Helpers.Loc.T("호스트 메뉴", "Host menu") + $": {Host.Alias} ({Host.FullConnectionLabel})";
        ToolTipService.SetToolTip(MenuButton, menuLabel);
        AutomationProperties.SetName(MenuButton, menuLabel);

        ConnectMenuItem.Visibility = DeleteSeparator.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        EditSeparator.Visibility = EditMenuItem.Visibility = OrganizeMenuItem.Visibility =
            DuplicateMenuItem.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        RouteMenuItem.Visibility = AuthenticationAliasMenuItem.Visibility =
            editable && !Host.IsTelnet ? Visibility.Visible : Visibility.Collapsed;
        ConnectMenuItem.Text = Helpers.Loc.T("연결", "Connect");
        RouteMenuItem.Text = Helpers.Loc.T("다른 경로로 연결…", "Connect via another route…");
        EditMenuItem.Text = Helpers.Loc.T("연결 정보 편집…", "Edit connection…");
        OrganizeMenuItem.Text = Helpers.Loc.T("이름·그룹·태그 편집…", "Edit name, group and tags…");
        DuplicateMenuItem.Text = Helpers.Loc.T("복제…", "Duplicate…");
        AuthenticationAliasMenuItem.Text = Helpers.Loc.T("팀 공유용 인증 이름…", "Authentication name for team sharing…");
        DeleteMenuItem.Text = Host.IsHistoryEntry
            ? Helpers.Loc.T("기록에서 지우기", "Remove from history")
            : Helpers.Loc.T("삭제…", "Delete…");

        OutcomeDot.Visibility = Host.HasOutcome ? Visibility.Visible : Visibility.Collapsed;
        OutcomeDot.Fill = Helpers.ThemeResources.Brush(this, Host.Outcome switch
        {
            "Success" => "StatusGreen",
            "Failed" => "StatusRed",
            "Cancelled" => "StatusAmber",
            _ => "StatusIdle",
        });
        var outcomeLabel = Host.Outcome switch
        {
            "Success" => Helpers.Loc.T("연결 성공", "Connection succeeded"),
            "Failed" => Helpers.Loc.T("연결 실패", "Connection failed"),
            "Cancelled" => Helpers.Loc.T("연결 취소", "Connection cancelled"),
            _ => "",
        };
        ToolTipService.SetToolTip(OutcomeDot, outcomeLabel);
        AutomationProperties.SetName(OutcomeDot, outcomeLabel);
    }

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
        => CardRoot.Background = Helpers.ThemeResources.Brush(this, "CardBgHover");

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e)
        => CardRoot.Background = Helpers.ThemeResources.Brush(this, "CardBg");
}
