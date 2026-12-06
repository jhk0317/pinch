using System.Windows.Threading;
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
        if (start) widget.Start();
        return [widget];
    }
}
