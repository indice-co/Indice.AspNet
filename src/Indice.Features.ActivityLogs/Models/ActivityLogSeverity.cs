namespace Indice.Features.ActivityLogs.Models;

/// <summary>The severity of an activity, independent of whether it succeeded.</summary>
public enum ActivityLogSeverity
{
    /// <summary>A routine activity.</summary>
    Low = 0,
    /// <summary>An activity that needs attention, such as a blocked attempt.</summary>
    Medium = 1,
    /// <summary>An activity indicating a critical problem.</summary>
    High = 2
}
