namespace ItslearningDownloader.Models;

/// <summary>
/// Represents a downloadable file attachment belonging to a lecture.
/// </summary>
public sealed record Attachment(string FileName, string DownloadUrl);
