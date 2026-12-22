using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using sutty.Command;
using sutty.UI.Helpers;
using System;
using System.IO;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class SessionView
{
    private async void Packs_Click(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            var root = button.XamlRoot;
            var store = new ExtensionPacks(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "Sutty", "Extensions"));
            PackInfo[] catalog = [];
            while (!IsDetached)
            {
                var list = new StackPanel { Spacing = 6 };
                var search = new TextBox { PlaceholderText = Loc.T("이름 검색", "Search by name") };
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(search);
                panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320 });
                var dialog = new ContentDialog
                {
                    XamlRoot = root, Title = Loc.T("명령 팩", "Command packs"), Content = panel,
                    PrimaryButtonText = Loc.T("GitHub 조회", "Browse GitHub"),
                    SecondaryButtonText = Loc.T("JSON 가져오기", "Import JSON"),
                    CloseButtonText = Loc.T("닫기", "Close")
                };
                Func<Task>? action = null;
                bool inserted = false;
                async Task<bool> Confirm(string title, string body, string accept) =>
                    await new ContentDialog
                    {
                        XamlRoot = root, Title = title,
                        Content = new ScrollViewer { MaxHeight = 300, Content = new TextBlock
                            { Text = body, TextWrapping = TextWrapping.Wrap } },
                        PrimaryButtonText = accept, CloseButtonText = Loc.T("취소", "Cancel")
                    }.ShowThemedAsync() == ContentDialogResult.Primary && !IsDetached;

                async Task Review(CommandPack pack, string source)
                {
                    if (IsDetached) return;
                    if (await Confirm($"{pack.Name} ({pack.Id}) v{pack.Version} · API 1 · preview",
                        source + "\n" + Loc.T("해시는 게시자의 신뢰성을 보장하지 않습니다. 명령을 검토하세요.",
                        "Hashes do not establish publisher trust. Review every command.") +
                        "\n\n" + string.Join("\n", pack.Commands), Loc.T("설치 / 갱신", "Install / update")))
                        store.Install(pack, _lifetimeToken);
                }
                void Add(string label, Func<Task> run)
                {
                    var item = new Button { Content = label };
                    item.Click += (_, _) => { action = run; dialog.Hide(); };
                    list.Children.Add(item);
                }
                void Render()
                {
                    list.Children.Clear();
                    bool Match(string name) => name.Contains(search.Text, StringComparison.OrdinalIgnoreCase);
                    foreach (var state in store.Installed())
                    {
                        var p = state.Current;
                        if (!Match(p.Name)) continue;
                        list.Children.Add(new TextBlock { Text = $"{p.Name} ({p.Id}) v{p.Version} · API 1 · preview", TextWrapping = TextWrapping.Wrap });
                        if (state.Enabled)
                            foreach (var command in p.Commands)
                                Add(command, async () =>
                                {
                                    if (await Confirm(p.Name, command + "\n\n" + Loc.T(
                                        "현재 탭의 입력 내용을 바꿉니다. 실행 전 대상을 확인하세요.",
                                        "Replace this tab's draft. Check the target before running."),
                                        Loc.T("입력창에 넣기", "Insert draft")))
                                    {
                                        CommandBox.Text = command;
                                        inserted = true;
                                    }
                                });
                        Add(state.Enabled ? Loc.T("비활성화", "Disable") : Loc.T("활성화", "Enable"),
                            () => { store.Toggle(p.Id); return Task.CompletedTask; });
                        if (state.Previous != null)
                            Add(Loc.T("이전 버전 복원", "Restore previous") + $" v{state.Previous.Version}",
                                () => { store.Restore(p.Id); return Task.CompletedTask; });
                        Add(Loc.T("삭제", "Remove"), async () =>
                        {
                            if (await Confirm(p.Name, p.Id, Loc.T("삭제", "Remove"))) store.Remove(p.Id);
                        });
                    }
                    foreach (var entry in catalog)
                        if (Match(entry.Name))
                            Add($"GitHub · {entry.Name} v{entry.Version} · API 1 · preview",
                                async () => await Review(await ExtensionPacks.DownloadAsync(entry, _lifetimeToken),
                                    "GitHub · SHA-256 " + entry.Sha256));
                }
                search.TextChanged += (_, _) => Render();
                Render();
                var result = await dialog.ShowThemedAsync();
                if (IsDetached) return;
                if (action != null) await action();
                else if (result == ContentDialogResult.Primary)
                    catalog = await ExtensionPacks.CatalogAsync(_lifetimeToken);
                else if (result == ContentDialogResult.Secondary)
                {
                    var picker = new FileOpenPicker(root.ContentIslandEnvironment.AppWindowId);
                    picker.FileTypeFilter.Add(".json");
                    if (await picker.PickSingleFileAsync() is { } file)
                    {
                        using var stream = File.OpenRead(file.Path);
                        if (stream.Length > 65536) throw new InvalidDataException();
                        var bytes = new byte[stream.Length];
                        await stream.ReadExactlyAsync(bytes, _lifetimeToken);
                        await Review(ExtensionPacks.Parse(bytes), Loc.T("로컬 파일 · 미검증", "Local file · unverified"));
                    }
                }
                else return;
                if (inserted)
                {
                    CommandBox.Focus(FocusState.Programmatic);
                    return;
                }
            }
        }
        catch (Exception) when (IsDetached) { }
        catch (Exception)
        {
            await ShowTranscriptNoticeAsync(Loc.T("팩 작업 실패. 네트워크, 파일 형식, 해시와 버전을 확인하세요.",
                "Pack operation failed. Check network, format, digest and version."));
        }
        finally { button.IsEnabled = true; }
    }
}
