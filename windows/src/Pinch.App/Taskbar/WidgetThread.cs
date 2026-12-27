using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>
/// Runs the taskbar widget on a thread of its own. The widget's window is a child of Explorer's taskbar, and Windows
/// joins the input state (mouse capture, focus) of a child window's thread with its parent's. On the app's main thread
/// that let Explorer release the menu's mouse capture right after a click on the widget, closing the menu at once,
/// and tied the overlay's animations to Explorer's responsiveness. Here only this thread is joined to Explorer.
/// Everything the rest of the app asks of the widget goes through this class, which is safe to call from any thread.
/// </summary>
public sealed class WidgetThread : IDisposable
{
    readonly Thread thread;
    readonly Dispatcher dispatcher;
    readonly WidgetController controller;
    readonly object gate = new();
    readonly Dictionary<Agent, (RectD? Rect, double Width)> places = [];

    /// <summary>The widget was clicked (raised on the widget's thread); the rectangle is the widget in physical screen pixels.</summary>
    public event Action<RectD>? Clicked;

    public WidgetThread(IReadOnlyDictionary<Agent, Skin> skins, bool attach)
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? created = null;
        WidgetController? built = null;
        Exception? failure = null;
        thread = new Thread(() =>
        {
            try
            {
                created = Dispatcher.CurrentDispatcher;
                built = new WidgetController(skins, created);
                built.Clicked += rect => Clicked?.Invoke(rect);
                built.Host.Located += Publish;
            }
            catch (Exception e)
            {
                failure = e;
            }
            ready.Set();
            if (failure is null) Dispatcher.Run();
        })
        { IsBackground = true, Name = "Pinch taskbar widget" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (failure is not null) throw new InvalidOperationException("the taskbar widget could not be built", failure);
        dispatcher = created!;
        controller = built!;
        dispatcher.BeginInvoke(() =>
        {
            controller.Start(attach);
            Publish();
        });
    }

    /// <summary>Where the overlay's leap starts and ends: the taskbar character's rectangle on screen in physical pixels, when the widget shows.</summary>
    public RectD? ScreenRect(Agent agent)
    {
        lock (gate) return places.GetValueOrDefault(agent).Rect;
    }

    /// <summary>The taskbar character's width in DIPs (the overlay starts its leap at that size).</summary>
    public double SpriteWidth(Agent agent)
    {
        lock (gate) return places.GetValueOrDefault(agent).Width;
    }

    public void Apply(WidgetState state) => dispatcher.BeginInvoke(() =>
    {
        controller.Apply(state);
        Publish();
    });

    public void SetHiddenForJump(Agent agent, bool hidden) => dispatcher.BeginInvoke(() =>
    {
        controller.SetHiddenForJump(agent, hidden);
        Publish();
    });

    /// <summary>Copies what the app's thread reads (on the widget's thread, after anything that may move the widget).</summary>
    void Publish()
    {
        lock (gate)
            foreach (var agent in Enum.GetValues<Agent>()) places[agent] = (controller.ScreenRect(agent), controller.SpriteWidth(agent));
    }

    public void Dispose()
    {
        if (!dispatcher.HasShutdownStarted)
        {
            dispatcher.Invoke(controller.Dispose);
            dispatcher.InvokeShutdown();
        }
        thread.Join(TimeSpan.FromSeconds(2));
    }
}
