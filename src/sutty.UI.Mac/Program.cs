using Avalonia;

namespace sutty.UI.Mac;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => AppBuilder.Configure<App>()
        .UseAvaloniaNative()
        .UseSkia()
        .UseHarfBuzz()
        .StartWithClassicDesktopLifetime(args);
}
