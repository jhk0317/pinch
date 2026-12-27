using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>With both tools: the tool's name over its usage, and its usage page as a link instead of a row of its own (the Mac's <c>UsageMenuHeader</c>).</summary>
public sealed class UsageHeader : Border
{
    /// <param name="link">False while there is no usage to have details of (Claude Code's before it is turned on).</param>
    public UsageHeader(AppModel model, Agent agent, bool link, MenuTheme? theme = null)
    {
        var colors = theme ?? MenuTheme.Current();
        Padding = new Thickness(22 - MenuWindow.Inset, 6, 14 - MenuWindow.Inset, 0);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        var row = new DockPanel { LastChildFill = false };
        Child = row;
        row.Children.Add(new TextBlock { Text = Strings.Name(agent), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = colors.Text });
        if (!link) return;
        var words = new TextBlock { Text = model.Strings.T("usage.details") + " ↗", FontSize = 11, Foreground = colors.Secondary };
        var details = new Border
        {
            Child = words, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 0),
            ToolTip = model.Strings.T("menu.usageDetails", agent),
        };
        AutomationProperties.SetName(details, model.Strings.T("menu.usageDetails", agent));
        details.MouseEnter += (_, _) => { details.Background = colors.Hover; words.Foreground = colors.Text; };
        details.MouseLeave += (_, _) => { details.Background = Brushes.Transparent; words.Foreground = colors.Secondary; };
        details.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            (Window.GetWindow(this) as MenuWindow)?.CloseAll();
            model.OpenUsagePage(agent);
        };
        DockPanel.SetDock(details, Dock.Right);
        row.Children.Add(details);
    }
}
