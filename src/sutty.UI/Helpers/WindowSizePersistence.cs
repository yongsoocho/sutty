using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using sutty.Setting;
using sutty.UI.Services;
using System;
using Windows.Graphics;

namespace sutty.UI.Helpers;

/// <summary>
/// 창 크기를 settings.json에 기억해 두고 다음 실행 때 복원한다.
/// 드래그 리사이즈 중에는 Changed 이벤트가 수십 번 발생하므로
/// 디바운스(마지막 변경 후 600ms)로 최종 크기만 저장한다.
/// </summary>
public static class WindowSizePersistence
{
    public static void Attach(
        Window window,
        Func<AppSettings, SizeInt32> load,
        Action<AppSettings, SizeInt32> store)
    {
        var appWindow = window.AppWindow;

        // 저장된 크기를 복원한다. 없으면 기본 크기로 시작한다. 둘 다 작업 영역 안에 맞춘다.
        var saved = load(SettingsService.Current);
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96d;
        var workArea = DisplayArea
            .GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest)
            .WorkArea;
        var (width, height) = InitialWindowSize.Fit(
            saved.Width, saved.Height, scale, workArea.Width, workArea.Height);
        ResizeClient(appWindow, new SizeInt32(width, height));
        var (x, y) = InitialWindowSize.Place(
            appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height,
            workArea.X, workArea.Y, workArea.Width, workArea.Height);
        if (x != appWindow.Position.X || y != appWindow.Position.Y)
            appWindow.Move(new PointInt32(x, y));
        // 앱이 정한 크기는 사용자가 고른 크기가 아니므로 저장하지 않는다.
        var applied = appWindow.ClientSize;

        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(600);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => SaveNow();

        appWindow.Changed += (_, args) =>
        {
            if (!args.DidSizeChange) return;
            timer.Stop();
            timer.Start(); // 디바운스: 마지막 리사이즈만 저장
        };

        window.Closed += (_, _) =>
        {
            if (timer.IsRunning)
            {
                timer.Stop();
                SaveNow(); // 닫히기 직전에 미저장분 반영
            }
        };

        void SaveNow()
        {
            // 최대화/최소화 상태의 크기는 저장하지 않는다 (복원 시 이상해짐)
            if (appWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored })
                return;

            if (appWindow.ClientSize == applied)
                return;
            applied = default; // 한 번 바꾼 뒤에는 같은 크기로 돌아와도 사용자가 고른 크기다.

            store(SettingsService.Current, appWindow.ClientSize);
            SettingsService.Save();
        }
    }

    /// <summary>AppWindow adds the height of the title bar that this window draws itself. Take it off again.</summary>
    public static void ResizeClient(AppWindow window, SizeInt32 size)
    {
        window.ResizeClient(size);
        var extra = window.ClientSize.Height - size.Height;
        if (extra > 0)
            window.ResizeClient(new SizeInt32(size.Width, size.Height - extra));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
