namespace ItslearningDownloader.Writing;

/// <summary>
/// Summary of files created and skipped during an Obsidian export run.
/// </summary>
public sealed record WriteSummary(IReadOnlyList<string> CreatedFiles, IReadOnlyList<string> SkippedFiles);
