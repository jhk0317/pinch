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
        var skins = Enum.GetValues<Agent>().ToDictionary(a => a, a => Skin.Load(model.SkinPath(a)));
        var faces = skins.ToDictionary(s => s.Key, s => (System.Windows.Media.ImageSource)new SpriteImages(s.Value).Body("idle"));
        // The widget runs on a thread of its own (see WidgetThread); the rest of the UI stays on this one.
        var widget = new WidgetThread(skins, attach: start);
        var tray = new TrayIcon(skins);
        var menus = new MenuHost(dispatcher);
        var sounds = new SoundPlayer(model.SoundsDirectory);
        sounds.Prepare(model.Prefs.SoundId);
        model.Preferences.Changed += () => sounds.Prepare(model.Prefs.SoundId);
        var desk = new BubbleDesk(model);
        var overlays = skins.ToDictionary(s => s.Key, s => new OverlayController(model, s.Key, s.Value, widget, sounds, desk, dispatcher));

        void Refresh()
        {
            var state = WidgetState.From(model);
            widget.Apply(state);
            tray.SetFrame(state.Characters[0].Agent, state.Broken ? "worried" : "idle");
            tray.SetTooltip(WidgetController.TrayTooltip(state, DateTimeOffset.Now));
        }
        model.StateChanged += Refresh;
        model.ScreensAsleepChanged += _ => Refresh();
        Refresh();

        widget.Clicked += rect => dispatcher.BeginInvoke(() => OpenMenu(menus, model, faces, rect));
        tray.MenuRequested += _ => OpenMenu(menus, model, faces, null);
        foreach (var overlay in overlays.Values)
        {
            desk.Add(overlay);
            overlay.Selected += model.Activate;
            model.ScreensAsleepChanged += overlay.SetScreensAsleep;
        }
        // Settings' previews use the same player, so there is one audio output.
        model.SoundPreview = (soundId, kind, volume) => sounds.Play(kind, soundId, volume);
        model.Present += (agent, commands) => overlays[agent].Perform(commands);
        model.RestingMoodChanged += (agent, mood) => overlays[agent].SetRestingMood(mood);
        model.NamesChanged += desk.Refresh;
        IReadOnlyList<IDisposable> parts = [menus, .. overlays.Values, tray, widget, sounds];
        if (!start) return parts;
        // Dev aid: NOTIFIER_OPEN=menu opens the menu once the widget is up.
        if (Environment.GetEnvironmentVariable("NOTIFIER_OPEN") == "menu")
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                OpenMenu(menus, model, faces, null);
            };
            timer.Start();
        }
        return parts;
    }

    /// <param name="widget">The widget's rectangle in physical screen pixels (the menu opens above it), or null for the tray icon (at the pointer).</param>
    static void OpenMenu(MenuHost menus, AppModel model, IReadOnlyDictionary<Agent, System.Windows.Media.ImageSource> faces, RectD? widget) =>
        menus.Open(() => MenuBuilder.Build(model, faces, DateTimeOffset.Now), widget);
}
