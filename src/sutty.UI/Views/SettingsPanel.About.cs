using Microsoft.UI.Xaml;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;

namespace sutty.UI.Views;

public sealed partial class SettingsPanel
{
    private async void OpenLicense_Click(object sender, RoutedEventArgs e)
    {
        if (!await OpenShippedDocumentAsync("LICENSE.txt", "LICENSE"))
            ShowSaveStatus("라이선스 전문을 열 수 없습니다.", "Could not open the license.", "StatusRed");
    }

    private async void OpenNotices_Click(object sender, RoutedEventArgs e)
    {
        if (!await OpenShippedDocumentAsync("THIRD_PARTY_NOTICES.txt", "THIRD_PARTY_NOTICES.txt"))
            ShowSaveStatus("오픈소스 고지를 열 수 없습니다.", "Could not open the open-source notices.", "StatusRed");
    }

    /// <summary>Opens a document shipped with this build, so it works offline; the web copy is the fallback.</summary>
    private static async Task<bool> OpenShippedDocumentAsync(string fileName, string repositoryPath)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, fileName);
            if (await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path))) return true;
        }
        catch (Exception)
        {
            // Missing file or no usable .txt handler: try the web copy below.
        }

        try
        {
            return await Launcher.LaunchUriAsync(new Uri("https://github.com/yongsoocho/sutty/blob/main/" + repositoryPath));
        }
        catch (Exception)
        {
            return false;
        }
    }
}
