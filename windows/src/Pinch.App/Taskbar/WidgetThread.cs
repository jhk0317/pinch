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
    RectD? clawdRect;
    double spriteWidth = WidgetLayout.ClawdSize.Width;

    /// <summary>The widget was clicked (raised on the widget's thread); the rectangle is the widget in physical screen pixels.</summary>
    public event Action<RectD>? Clicked;

    public WidgetThread(Skin skin, bool attach)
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
                built = new WidgetController(skin, created);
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

    /// <summary>The taskbar Clawd's rectangle on screen in physical pixels, when the widget shows (for where the overlay leaps from).</summary>
    public RectD? ClawdScreenRect
    {
        get
        {
            lock (gate) return clawdRect;
        }
    }

    /// <summary>The taskbar Clawd's width in DIPs (the overlay starts its leap at that size).</summary>
    public double SpriteWidth => Volatile.Read(ref spriteWidth);

    public void Apply(WidgetState state) => dispatcher.BeginInvoke(() =>
    {
        controller.Apply(state);
        Publish();
    });

    public void SetHiddenForJump(bool hidden) => dispatcher.BeginInvoke(() =>
    {
        controller.SetHiddenForJump(hidden);
        Publish();
    });

    /// <summary>Copies what the app's thread reads (on the widget's thread, after anything that may move the widget).</summary>
    void Publish()
    {
        var rect = controller.Host.ClawdScreenRect();
        lock (gate) clawdRect = rect;
        Volatile.Write(ref spriteWidth, controller.View.SpriteWidth);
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
