using System.ComponentModel;
using System.Runtime.CompilerServices;
using Pinch.Core;

namespace Pinch.App;

/// <summary>What the menu's usage part shows (the Mac's <c>UsageMenuState</c>); changed on the UI thread only.</summary>
public sealed class UsageMenuState : INotifyPropertyChanged
{
    UsageReading? reading;
    bool refreshing;
    UsageRefreshProblem? problem;
    bool installed;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The numbers, or null when usage is off or nothing came in yet.</summary>
    public UsageReading? Reading { get => reading; set => Set(ref reading, value); }
    /// <summary>A <c>/usage</c> run is going.</summary>
    public bool Refreshing { get => refreshing; set => Set(ref refreshing, value); }
    /// <summary>The orange note after a run that didn't refresh.</summary>
    public UsageRefreshProblem? Problem { get => problem; set => Set(ref problem, value); }
    /// <summary>Pinch's status line is in Claude Code's settings.</summary>
    public bool Installed { get => installed; set => Set(ref installed, value); }

    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
