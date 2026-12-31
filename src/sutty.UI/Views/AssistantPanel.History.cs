using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using sutty.Command;
using sutty.Core.Plugins;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

public sealed partial class AssistantPanel
{
    internal string ChatId { get; private set; } = Guid.NewGuid().ToString("N");

    internal void StorageError() => ShowStatus(T("대화 기록을 읽거나 저장하지 못했습니다. 로컬 데이터를 확인하세요.",
        "Could not access chat history. Check local storage."), true);

    internal void RestoreChat(ChatHeader header)
    {
        var turns = ChatStore.Load(header.Id);
        if (turns.Count == 0) throw new InvalidDataException();
        var index = Array.IndexOf(_providers, header.Provider);
        if (index < 0) throw new InvalidOperationException();
        ChatId = header.Id;
        if (header.Provider == AiProvider.Vllm)
            _server = AiAssistantClient.NormalizeServer(header.Server) ?? throw new InvalidDataException();
        Provider.SelectedIndex = index;
        Server.Text = _server;
        ShowProviderTexts();
        Model.Text = turns[^1].Prompt.Model;
        LoadKey();
        Topic = header.Title;
        Provider.IsEnabled = Server.IsEnabled = false;
        Welcome.Visibility = Visibility.Collapsed;
        WelcomeMascot.Visibility = Welcome.Visibility;
        WelcomeMascot.Refresh();
        foreach (var turn in turns)
        {
            var block = new StackPanel { Spacing = 10 };
            AddSavedImages(block, turn.Id, turn.Prompt.Images);
            block.Children.Add(Bubble("PromptTemplate", turn.Prompt.Question));
            Messages.Children.Add(block);
            if (turn.Reply != null)
                CompleteTurn(block, turn.Prompt.Question, turn.Prompt.Model, turn.Reply, turn == turns[^1]);
            else block.Children.Add(Wrapped(T("저장된 답변 없음", "No saved reply")));
        }
    }

    private void AddSavedImages(StackPanel block, long turn, string[] names)
    {
        if (names.Length == 0) return;
        StackPanel? row = null;
        for (int i = 0; i < names.Length; i++)
        {
            if (i % 3 == 0)
            {
                row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right };
                block.Children.Add(row);
            }
            var slot = i;
            var name = names[i];
            var image = new Image { Width = 76, Height = 76, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
            var button = new Button { Content = image, Padding = new Thickness(0), CornerRadius = new CornerRadius(9) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Loaded += async (_, _) =>
            {
                if (image.Source != null || _closed) return;
                try
                {
                    image.Source = await LoadPhotoAsync(turn, slot, true);
                }
                catch { button.Content = new TextBlock { Text = name, MaxWidth = 76, TextTrimming = TextTrimming.CharacterEllipsis }; }
            };
            button.Click += async (_, _) =>
            {
                if (_closed) return;
                try
                {
                    var bitmap = await LoadPhotoAsync(turn, slot, false);
                    if (_closed || !IsLoaded || IsSettingsOpen) return;
                    OpenPreview(name, new Image { Source = bitmap, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform });
                }
                catch { if (!_closed) StorageError(); }
            };
            row!.Children.Add(button);
        }
    }

    private static async Task<BitmapImage> LoadPhotoAsync(long turn, int slot, bool thumbnail)
    {
        var bytes = await Task.Run(() => ChatStore.Image(turn, slot));
        using var source = new MemoryStream(bytes, false);
        using var stream = source.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if ((ulong)decoder.PixelWidth * decoder.PixelHeight > 48_000_000) throw new InvalidDataException();
        stream.Seek(0);
        var bitmap = new BitmapImage();
        if (thumbnail)
        {
            if (decoder.PixelWidth >= decoder.PixelHeight) bitmap.DecodePixelWidth = 240;
            else bitmap.DecodePixelHeight = 240;
        }
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
