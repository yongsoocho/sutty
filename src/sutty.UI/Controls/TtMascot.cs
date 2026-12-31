using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using sutty.Setting;
using sutty.UI.Helpers;
using Windows.UI.ViewManagement;

namespace sutty.UI.Controls;

// WinUI renders static SVG. Play the supplied 24x24 SVG groups in their CSS order.
public sealed class TtMascot : UserControl
{
    private readonly Image _image = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly List<SvgImageSource> _frames = new();
    private int _index;
    private int _revision;
    private string? _theme;

    public bool Error { get; set; }
    public bool Writing { get; set; }

    public bool IsActive
    {
        get => Visibility == Visibility.Visible;
        set
        {
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        }
    }

    public TtMascot()
    {
        Content = _image;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsHitTestVisible = false;
        _clock.Tick += (_, _) =>
        {
            _index = (_index + 1) % _frames.Count;
            _image.Source = _frames[_index];
        };
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => { _revision++; _clock.Stop(); };
    }

    internal async void Refresh()
    {
        _clock.Stop();
        int revision = ++_revision;
        if (!IsLoaded || Visibility != Visibility.Visible) return;
        var theme = SettingsService.Current.Theme;
        try
        {
            if (_frames.Count == 0 || theme != _theme)
            {
                var frames = await LoadFramesAsync(theme);
                if (revision != _revision) return;
                _frames.Clear();
                _frames.AddRange(frames);
                _theme = theme;
            }
            if (!IsLoaded || Visibility != Visibility.Visible || _frames.Count == 0) return;
            _index = 0;
            _image.Source = _frames[0];
            if (_frames.Count > 1 && new UISettings().AnimationsEnabled)
            {
                _clock.Interval = TimeSpan.FromMilliseconds(Error ? 130 : 260);
                _clock.Start();
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"tt mascot: {error.GetType().Name}");
        }
    }

    private async Task<List<SvgImageSource>> LoadFramesAsync(string theme)
    {
        using var asset = typeof(TtMascot).Assembly.GetManifestResourceStream(Error ? "sutty.tt.error.svg" : Writing ? "sutty.tt.writing.svg" : "sutty.tt.idle.svg")!;
        var svg = XElement.Load(asset);
        var ns = svg.Name.Namespace;
        var colors = ThemeManager.Find(theme).Colors;
        var stops = svg.Descendants(ns + "stop").ToArray();
        stops[0].SetAttributeValue("stop-color", "#" + colors["GradientStart"].TrimStart('#'));
        stops[1].SetAttributeValue("stop-color", "#" + colors["GradientEnd"].TrimStart('#'));
        // Lighten the theme midpoint so the cheeks stand out against the body.
        byte Cheek(int i)
        {
            int Component(string key) => Convert.ToInt32(colors[key].TrimStart('#').Substring(i, 2), 16);
            return (byte)(153 + (Component("GradientStart") + Component("GradientEnd")) / 5);
        }
        foreach (var path in svg.Descendants(ns + "path").Where(p => (string?)p.Attribute("fill") == "#6FE3D6"))
            path.SetAttributeValue("fill", $"#{Cheek(0):X2}{Cheek(2):X2}{Cheek(4):X2}");
        var frames = new List<SvgImageSource>();
        var unique = new Dictionary<string, SvgImageSource>();
        var groups = svg.Elements(ns + "g").ToArray();
        var offsets = new[] { 0, -1, 1, -1, 0, 0 };
        for (int i = 0; i < (Error ? offsets.Length : groups.Length); i++)
        {
            var frame = new XElement(svg.Name, svg.Attributes(), svg.Element(ns + "defs"), svg.Elements(ns + "path"),
                Error ? new XElement(ns + "g", new XAttribute("transform", $"translate({offsets[i]} 0)"), groups[0].Elements()) : groups[i].Elements());
            var xml = frame.ToString(SaveOptions.DisableFormatting);
            if (!unique.TryGetValue(xml, out var source))
            {
                using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(xml));
                using var stream = bytes.AsRandomAccessStream();
                source = new SvgImageSource { RasterizePixelWidth = 168 };
                if (await source.SetSourceAsync(stream) != SvgImageSourceLoadStatus.Success)
                    throw new InvalidDataException();
                unique.Add(xml, source);
            }
            frames.Add(source);
        }
        return frames;
    }
}
