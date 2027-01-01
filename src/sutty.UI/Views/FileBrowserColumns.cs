using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.UI.Helpers;
using sutty.UI.Services;

namespace sutty.UI.Views;

internal static class FileBrowserColumns
{
    // A second click on the same heading turns the order around.
    internal static (FileBrowserSort, bool) NextSort((FileBrowserSort By, bool Descending) now, object heading)
    {
        var by = (FileBrowserSort)int.Parse((string)((FrameworkElement)heading).Tag, System.Globalization.CultureInfo.InvariantCulture);
        return (by, by == now.By && !now.Descending);
    }

    internal static void Show((FileBrowserSort By, bool Descending) sort, Button name, Button size, Button date)
    {
        foreach (var (button, by, title) in new[]
                 {
                     (name, FileBrowserSort.Name, Loc.T("이름", "Name")), (size, FileBrowserSort.Size, Loc.T("크기", "Size")),
                     (date, FileBrowserSort.Modified, Loc.T("수정일", "Modified")),
                 })
        {
            var isSorted = by == sort.By;
            button.Content = isSorted ? $"{title} {(sort.Descending ? "↓" : "↑")}" : title;
            var order = sort.Descending ? Loc.T("내림차순", "descending") : Loc.T("오름차순", "ascending");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, isSorted ? $"{title}, {order}" : title);
        }
    }

    internal static void FitDate(UIElement heading, double width) =>
        heading.Visibility = width >= 330 ? Visibility.Visible : Visibility.Collapsed;
}
