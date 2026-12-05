using ItslearningDownloader.Models;

namespace ItslearningDownloader.Desktop.ViewModels;

/// <summary>
/// Represents a timestamped entry in the UI activity log.
/// </summary>
public sealed record ActivityLogEntry(DateTimeOffset Timestamp, SyncProgressLevel Level, string Message)
{
    public string FormattedTimestamp => Timestamp.ToLocalTime().ToString("HH:mm:ss");

    public string LevelTag => Level switch
    {
        SyncProgressLevel.Warning => "WARN",
        SyncProgressLevel.Error => "ERR",
        _ => "INFO"
    };

    public bool IsWarning => Level == SyncProgressLevel.Warning;

    public bool IsError => Level == SyncProgressLevel.Error;
}
