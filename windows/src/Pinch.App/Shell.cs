using System.IO;
using System.Windows.Threading;
using Pinch.App.Menu;
using Pinch.App.Overlay;
using Pinch.App.Taskbar;
using Pinch.Core;

namespace Pinch.App;

/// <summary>Builds the visible parts (taskbar widget, tray icon, menu, overlay) around the model.</summary>
public static class Shell
{
    /// <param name="start">False for the self-test: build everything, attach nothing.</param>
    public static IReadOnlyList<IDisposable> Build(AppModel model, Dispatcher dispatcher, bool start)
    {
        var skin = Skin.Load(model.SkinPath);
        var widget = new WidgetController(model, skin, dispatcher);
        var menus = new MenuHost(dispatcher);
        widget.MenuRequested += (view, trayPoint) => OpenMenu(menus, model, view, trayPoint is not null);
        var overlay = new OverlayController(model, skin, widget, dispatcher);
        overlay.Selected += model.Acknowledge;
        model.Present += overlay.Perform;
        model.RestingMoodChanged += overlay.SetRestingMood;
        model.ScreensAsleepChanged += overlay.SetScreensAsleep;
        if (!start) return [menus, overlay, widget];
        widget.Start();
        // Dev aid: NOTIFIER_OPEN=menu opens the menu once the widget is up (with PINCH_SNAPSHOT, also a picture of it).
        if (Environment.GetEnvironmentVariable("NOTIFIER_OPEN") == "menu")
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                OpenMenu(menus, model, widget.View, atPointer: false);
            };
            timer.Start();
        }
        return [menus, overlay, widget];
    }

    static void OpenMenu(MenuHost menus, AppModel model, WidgetView view, bool atPointer) => menus.Open(() =>
    {
        var menu = MenuBuilder.Build(model, DateTimeOffset.Now);
        if (Environment.GetEnvironmentVariable("PINCH_SNAPSHOT") is { Length: > 0 } folder)
            menu.Opened += (_, _) => menu.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                () => Snapshots.Save(menu, Path.Combine(folder, "menu.png")));
        return menu;
    }, view, atPointer);
}
