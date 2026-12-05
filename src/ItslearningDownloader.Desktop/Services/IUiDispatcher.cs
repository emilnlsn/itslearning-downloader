namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Dispatches actions onto the UI thread.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>
    /// Runs the specified action on the UI thread.
    /// </summary>
    void Post(Action action);
}
