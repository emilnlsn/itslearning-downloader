namespace ItslearningDownloader.Models;

/// <summary>
/// Severity level for sync progress messages.
/// </summary>
public enum SyncProgressLevel
{
    Info,
    Warning,
    Error
}

/// <summary>
/// Reports progress and status messages during authentication, course discovery, and syncing.
/// </summary>
public sealed record SyncProgress(
    string Message,
    int? Current = null,
    int? Total = null,
    SyncProgressLevel Level = SyncProgressLevel.Info,
    string? Stage = null)
{
    /// <summary>
    /// Gets the completion percentage (0 to 100) when both <see cref="Current"/> and <see cref="Total"/> are available.
    /// </summary>
    public double? Percentage =>
        Current.HasValue && Total.HasValue && Total.Value > 0
            ? Math.Clamp((double)Current.Value / Total.Value * 100.0, 0.0, 100.0)
            : null;
}
