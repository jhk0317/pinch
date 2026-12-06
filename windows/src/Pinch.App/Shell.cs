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
        // The widget runs on a thread of its own (see WidgetThread); the rest of the UI stays on this one.
        var widget = new WidgetThread(skin, attach: start);
        var tray = new TrayIcon(skin);
        var menus = new MenuHost(dispatcher);
        var overlay = new OverlayController(model, skin, widget, dispatcher);

        void Refresh()
        {
            var state = WidgetState.From(model);
            widget.Apply(state);
            tray.SetFrame(state.Broken ? "worried" : "idle");
            tray.SetTooltip(WidgetController.Tooltip(state, DateTimeOffset.Now));
        }
        model.StateChanged += Refresh;
        model.ScreensAsleepChanged += _ => Refresh();
        Refresh();

        widget.Clicked += rect => dispatcher.BeginInvoke(() => OpenMenu(menus, model, rect));
        tray.MenuRequested += _ => OpenMenu(menus, model, null);
        overlay.Selected += model.Activate;
        model.SoundPreview = overlay.PreviewSound;
        model.Present += overlay.Perform;
        model.RestingMoodChanged += overlay.SetRestingMood;
        model.ScreensAsleepChanged += overlay.SetScreensAsleep;
        IReadOnlyList<IDisposable> parts = [menus, overlay, tray, widget];
        if (!start) return parts;
        // Dev aid: NOTIFIER_OPEN=menu opens the menu once the widget is up.
        if (Environment.GetEnvironmentVariable("NOTIFIER_OPEN") == "menu")
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                OpenMenu(menus, model, null);
            };
            timer.Start();
        }
        return parts;
    }

    /// <param name="widget">The widget's rectangle in physical screen pixels (the menu opens above it), or null for the tray icon (at the pointer).</param>
    static void OpenMenu(MenuHost menus, AppModel model, RectD? widget) => menus.Open(() => MenuBuilder.Build(model, DateTimeOffset.Now), widget);
}
