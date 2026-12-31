using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using sutty.Setting;
using sutty.UI.Helpers;
using System;
using System.Collections.Generic;

namespace sutty.UI.Controls;

public sealed class LoadingLogo : UserControl
{
    private Storyboard? _loadingPulse;
    private DispatcherTimer? _delay;
    private bool _active;
    private string? _terminalTheme;

    public LoadingLogo()
    {
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => Stop();
        ActualThemeChanged += (_, _) => { if (Content != null) Paint(); };
    }

    public double LogoSize { get; set; } = 72;
    public int DelayMs { get; set; }

    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Refresh();
        }
    }

    internal void SetTerminalTheme(string theme)
    {
        _terminalTheme = theme;
        if (Content != null) Paint();
    }

    private void Stop()
    {
        _delay?.Stop();
        _delay = null;
        _loadingPulse?.Stop();
        _loadingPulse = null;
        Visibility = Visibility.Collapsed;
        Content = null;
    }

    private void Refresh()
    {
        Stop();
        if (!_active || !IsLoaded) return;
        if (DelayMs == 0)
        {
            Show();
            return;
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DelayMs) };
        _delay = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_delay != timer) return;
            _delay = null;
            Show();
        };
        timer.Start();
    }

    private void Show()
    {
        var template = (DataTemplate)Application.Current.Resources["TerminalLoadingLogo"];
        var logo = (Microsoft.UI.Xaml.Shapes.Path)template.LoadContent();
        logo.Width = logo.Height = LogoSize;
        Content = logo;
        Visibility = Visibility.Visible;
        Paint();
    }

    private void Paint()
    {
        var logo = (Microsoft.UI.Xaml.Shapes.Path)Content;
        var colors = ThemeManager.Find(_terminalTheme ?? SettingsService.Current.Theme).Colors;
        var gradient = new LinearGradientBrush
        {
            // Same direction as the gradient in Assets/sutty.svg.
            StartPoint = new Windows.Foundation.Point(0.08, 1),
            EndPoint = new Windows.Foundation.Point(0.92, 0),
        };
        _loadingPulse?.Stop();
        _loadingPulse = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled
            ? new Storyboard() : null;
        var start = ParseColor(colors.GetValueOrDefault("GradientStart"), 0x2E7CD6);
        var end = ParseColor(colors.GetValueOrDefault("GradientEnd"), 0x14A79C);
        // Keep the theme colors stationary. Delay each stop along the SVG gradient.
        const int segments = 8;
        for (int i = 0; i <= segments; i++)
        {
            double offset = (double)i / segments;
            byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * offset);
            var color = Windows.UI.Color.FromArgb(255, Blend(start.R, end.R),
                Blend(start.G, end.G), Blend(start.B, end.B));
            var stop = new GradientStop { Offset = offset, Color = color };
            gradient.GradientStops.Add(stop);
            if (_loadingPulse is null) continue;

            var wave = new ColorAnimationUsingKeyFrames
            {
                EnableDependentAnimation = true,
                RepeatBehavior = RepeatBehavior.Forever,
            };
            const int frames = 16;
            for (int frame = 0; frame <= frames; frame++)
            {
                double phase = (double)frame / frames - offset * 0.65;
                color.A = (byte)Math.Round(165 + 90 * Math.Cos(Math.Tau * phase));
                wave.KeyFrames.Add(new LinearColorKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1800d * frame / frames)),
                    Value = color,
                });
            }
            Storyboard.SetTarget(wave, stop);
            Storyboard.SetTargetProperty(wave, "Color");
            _loadingPulse.Children.Add(wave);
        }
        logo.Fill = gradient;
        _loadingPulse?.Begin();
    }

    private static Windows.UI.Color ParseColor(string? hex, uint fallback)
    {
        var value = hex is { Length: 7 } && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb)
            ? rgb
            : fallback;
        return Windows.UI.Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
