using sutty.Setting;

namespace sutty.UI.Mac;

/// <summary>Picks the Korean or English text for the language in the shared settings.</summary>
internal static class MacText
{
    public static string T(string korean, string english) =>
        SettingsService.Current.Language == "en" ? english : korean;
}
