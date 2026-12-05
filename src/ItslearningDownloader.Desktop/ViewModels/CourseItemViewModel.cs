using CommunityToolkit.Mvvm.ComponentModel;

namespace ItslearningDownloader.Desktop.ViewModels;

/// <summary>
/// Represents a selectable course entry in the desktop course list.
/// </summary>
public sealed partial class CourseItemViewModel : ObservableObject
{
    public CourseItemViewModel(int courseId, string title, bool isStarred, bool isSelected = true)
    {
        CourseId = courseId;
        Title = title;
        IsStarred = isStarred;
        IsSelected = isSelected;
    }

    public int CourseId { get; }

    public string Title { get; }

    public bool IsStarred { get; }

    public string StarBadgeText => IsStarred ? "Starred" : "Unstarred";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
