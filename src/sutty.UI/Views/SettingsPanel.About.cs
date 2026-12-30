using Microsoft.UI.Xaml;
using System;
using System.IO;
using Windows.Storage;
using Windows.System;

namespace sutty.UI.Views;

public sealed partial class SettingsPanel
{
    private static readonly Uri NoticesUri = new("https://github.com/yongsoocho/sutty/blob/main/THIRD_PARTY_NOTICES.txt");

    /// <summary>Opens the notices shipped with this build, so they work offline; the web copy is the fallback.</summary>
    private async void OpenNotices_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "THIRD_PARTY_NOTICES.txt");
            if (await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path))) return;
        }
        catch (Exception)
        {
            // Missing file or no usable .txt handler: try the web copy below.
        }

        try
        {
            if (await Launcher.LaunchUriAsync(NoticesUri)) return;
        }
        catch (Exception)
        {
            // Reported below.
        }

        ShowSaveStatus("오픈소스 고지를 열 수 없습니다.", "Could not open the open-source notices.", "StatusRed");
    }
}
