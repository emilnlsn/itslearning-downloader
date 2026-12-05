using CommunityToolkit.Mvvm.Input;

namespace ItslearningDownloader.Desktop.ViewModels;

/// <summary>
/// Represents a failed attachment download displayed in the Failures panel.
/// </summary>
public sealed class FailedAttachmentItemViewModel
{
    private readonly Action<string> _openUrl;

    public FailedAttachmentItemViewModel(
        string courseTitle,
        string lectureTitle,
        string fileName,
        string downloadUrl,
        string targetPath,
        string reason,
        Action<string> openUrl)
    {
        CourseTitle = courseTitle;
        LectureTitle = lectureTitle;
        FileName = fileName;
        DownloadUrl = downloadUrl;
        TargetPath = targetPath;
        Reason = reason;
        _openUrl = openUrl ?? throw new ArgumentNullException(nameof(openUrl));

        OpenUrlCommand = new RelayCommand(
            () => _openUrl(DownloadUrl),
            () => HasDownloadUrl);
    }

    public string CourseTitle { get; }

    public string LectureTitle { get; }

    public string FileName { get; }

    public string DownloadUrl { get; }

    public string TargetPath { get; }

    public string Reason { get; }

    public string LocationText =>
        !string.IsNullOrWhiteSpace(CourseTitle) && !string.IsNullOrWhiteSpace(LectureTitle)
            ? $"{CourseTitle} · {LectureTitle}"
            : !string.IsNullOrWhiteSpace(CourseTitle)
                ? CourseTitle
                : !string.IsNullOrWhiteSpace(LectureTitle)
                    ? LectureTitle
                    : TargetPath;

    public bool HasDownloadUrl =>
        !string.IsNullOrWhiteSpace(DownloadUrl) &&
        Uri.TryCreate(DownloadUrl.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public IRelayCommand OpenUrlCommand { get; }
}
