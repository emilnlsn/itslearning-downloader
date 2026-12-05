using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItslearningDownloader.Desktop.Services;
using ItslearningDownloader.Models;

namespace ItslearningDownloader.Desktop.ViewModels;

/// <summary>
/// Main view model coordinating configuration, Playwright setup, SSO auth, course selection, and vault syncing.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public const int MaxActivityLogEntries = 1000;

    private readonly IConfigService _configService;
    private readonly IPlatformService _platformService;
    private readonly IBrowserSetupService _browserSetupService;
    private readonly ISyncService _syncService;
    private readonly IUiDispatcher _uiDispatcher;
    private CancellationTokenSource? _operationCts;
    private long _operationSequence;

    public MainWindowViewModel(
        IConfigService configService,
        IPlatformService platformService,
        IBrowserSetupService browserSetupService,
        ISyncService syncService,
        IUiDispatcher uiDispatcher)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _platformService = platformService ?? throw new ArgumentNullException(nameof(platformService));
        _browserSetupService = browserSetupService ?? throw new ArgumentNullException(nameof(browserSetupService));
        _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));

        var config = _configService.Load();
        ItslearningUrl = config.ItslearningUrl ?? string.Empty;
        ObsidianVaultPath = config.ObsidianVaultPath;

        RefreshSessionStatus();
    }

    public ObservableCollection<CourseItemViewModel> Courses { get; } = [];

    public ObservableCollection<ActivityLogEntry> ActivityLog { get; } = [];

    public ObservableCollection<ActivityLogEntry> FilteredActivityLog { get; } = [];

    public ObservableCollection<FailedAttachmentItemViewModel> FailedAttachments { get; } = [];

    [ObservableProperty]
    public partial string ItslearningUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ObsidianVaultPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IncludeUnstarredCourses { get; set; }

    [ObservableProperty]
    public partial bool DownloadAttachments { get; set; } = true;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; set; }

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Ready.";

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool HasSavedSession { get; set; }

    [ObservableProperty]
    public partial string SessionStatusText { get; set; } = "No saved session (auth.json missing)";

    [ObservableProperty]
    public partial bool IsChromiumMissing { get; set; }

    [ObservableProperty]
    public partial bool IsCheckingChromium { get; set; }

    [ObservableProperty]
    public partial string ChromiumStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSummary { get; set; }

    [ObservableProperty]
    public partial int NotesCreatedCount { get; set; }

    [ObservableProperty]
    public partial int NotesSkippedCount { get; set; }

    [ObservableProperty]
    public partial int AttachmentsDownloadedCount { get; set; }

    [ObservableProperty]
    public partial int AttachmentsSkippedCount { get; set; }

    [ObservableProperty]
    public partial int AttachmentsFailedCount { get; set; }

    [ObservableProperty]
    public partial bool IsFailuresTabSelected { get; set; }

    [ObservableProperty]
    public partial bool ShowOnlyIssuesInLog { get; set; }

    public bool IsActivityLogTabSelected => !IsFailuresTabSelected;

    public bool HasFailures => FailedAttachments.Count > 0;

    public string FailuresTabLabel => HasFailures ? $"Failed ({FailedAttachments.Count})" : "Failed";

    public bool HasValidUrl =>
        !string.IsNullOrWhiteSpace(ItslearningUrl) &&
        Uri.TryCreate(ItslearningUrl.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public bool HasVaultPath => !string.IsNullOrWhiteSpace(ObsidianVaultPath);

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasCourses => Courses.Count > 0;

    public int SelectedCourseCount => Courses.Count(c => c.IsSelected);

    public string SelectionSummaryText => Courses.Count == 0
        ? "No courses loaded yet."
        : $"{SelectedCourseCount} of {Courses.Count} selected";

    /// <summary>
    /// Checks Playwright Chromium availability in the background after the window opens.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (IsCheckingChromium)
        {
            return;
        }

        IsCheckingChromium = true;
        try
        {
            var installed = await _browserSetupService.IsChromiumInstalledAsync();
            IsChromiumMissing = !installed;
            ChromiumStatusText = installed
                ? "Playwright Chromium ready."
                : "Playwright Chromium browser is not installed. Click 'Install Chromium' to enable SSO sign-in and syncing.";

            if (!installed)
            {
                AppendLog(SyncProgressLevel.Warning, ChromiumStatusText);
            }
        }
        catch (Exception ex)
        {
            IsChromiumMissing = true;
            ChromiumStatusText = $"Could not verify Playwright Chromium installation: {ex.Message}";
            AppendLog(SyncProgressLevel.Warning, ChromiumStatusText);
        }
        finally
        {
            IsCheckingChromium = false;
            InstallChromiumCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanModifyConfig))]
    private async Task BrowseVaultAsync()
    {
        ErrorMessage = null;
        try
        {
            var picked = await _platformService.PickFolderAsync("Select Obsidian Vault Folder", ObsidianVaultPath);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                ObsidianVaultPath = picked;
                SaveConfigInternal(announce: true);
            }
        }
        catch (Exception ex)
        {
            SurfaceError("Failed to select vault folder", ex);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenVault))]
    private void OpenVault()
    {
        ErrorMessage = null;
        try
        {
            _platformService.OpenFolder(ObsidianVaultPath);
        }
        catch (Exception ex)
        {
            SurfaceError("Failed to open vault folder", ex);
        }
    }

    [RelayCommand(CanExecute = nameof(CanModifyConfig))]
    private void SaveConfig()
    {
        ErrorMessage = null;
        try
        {
            SaveConfigInternal(announce: true);
        }
        catch (Exception ex)
        {
            SurfaceError("Failed to save configuration", ex);
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallChromium))]
    private async Task InstallChromiumAsync()
    {
        await RunOperationAsync(
            initialStatus: "Installing Playwright Chromium browser...",
            indeterminate: true,
            async (progress, ct) =>
            {
                await _browserSetupService.InstallChromiumAsync(progress, ct);
                IsChromiumMissing = false;
                ChromiumStatusText = "Playwright Chromium installed.";
                StatusMessage = "Playwright Chromium installed.";
            });
    }

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        SaveConfigQuietly();

        await RunOperationAsync(
            initialStatus: "Launching Chromium for SSO sign-in...",
            indeterminate: true,
            async (progress, ct) =>
            {
                var session = _configService.GetSessionStatus();
                var savedPath = await _syncService.SignInAsync(ItslearningUrl.Trim(), session.AuthFilePath, progress, ct);
                RefreshSessionStatus();
                StatusMessage = $"Signed in. Session saved to {Path.GetFileName(savedPath)}.";
            });
    }

    [RelayCommand(CanExecute = nameof(CanLoadCourses))]
    private async Task LoadCoursesAsync()
    {
        SaveConfigQuietly();

        await RunOperationAsync(
            initialStatus: "Loading courses from itslearning...",
            indeterminate: true,
            async (progress, ct) =>
            {
                var session = _configService.GetSessionStatus();
                var summaries = await _syncService.FetchCourseListAsync(
                    ItslearningUrl.Trim(),
                    session.AuthFilePath,
                    IncludeUnstarredCourses,
                    progress,
                    ct);

                SetCourses(summaries);
                RefreshSessionStatus();
                StatusMessage = $"Loaded {summaries.Count} course(s).";
            });
    }

    [RelayCommand(CanExecute = nameof(CanSelectCourses))]
    private void SelectAllCourses()
    {
        foreach (var course in Courses)
        {
            course.IsSelected = true;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSelectCourses))]
    private void SelectNoCourses()
    {
        foreach (var course in Courses)
        {
            course.IsSelected = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSyncSelected))]
    private async Task SyncSelectedAsync()
    {
        var selectedIds = Courses
            .Where(c => c.IsSelected)
            .Select(c => c.CourseId)
            .ToList();

        if (selectedIds.Count == 0)
        {
            return;
        }

        SaveConfigQuietly();
        ResetSummary();

        await RunOperationAsync(
            initialStatus: $"Syncing {selectedIds.Count} selected course(s)...",
            indeterminate: true,
            async (progress, ct) =>
            {
                var session = _configService.GetSessionStatus();
                var result = await _syncService.SyncCoursesAsync(
                    ItslearningUrl.Trim(),
                    session.AuthFilePath,
                    ObsidianVaultPath.Trim(),
                    selectedIds,
                    DownloadAttachments,
                    progress,
                    ct);

                ApplySummary(result);
                RefreshSessionStatus();
                ProgressValue = 100;
                IsProgressIndeterminate = false;
                StatusMessage = AttachmentsFailedCount > 0
                    ? $"Sync complete with {AttachmentsFailedCount} failed attachment(s): {NotesCreatedCount} note(s) created, {NotesSkippedCount} skipped."
                    : $"Sync complete: {NotesCreatedCount} note(s) created, {NotesSkippedCount} skipped.";
                AppendLog(
                    AttachmentsFailedCount > 0 ? SyncProgressLevel.Warning : SyncProgressLevel.Info,
                    StatusMessage);
            });
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        try
        {
            if (_operationCts is { IsCancellationRequested: false } cts)
            {
                StatusMessage = "Cancelling...";
                AppendLog(SyncProgressLevel.Warning, "Cancellation requested...");
                cts.Cancel();
            }
        }
        catch (ObjectDisposedException)
        {
            // Operation already finished.
        }
    }

    /// <summary>
    /// Requests cancellation for any in-flight background operation (used when closing the window).
    /// </summary>
    public void CancelCurrentOperation()
    {
        try
        {
            if (_operationCts is { IsCancellationRequested: false } cts)
            {
                cts.Cancel();
            }
        }
        catch (ObjectDisposedException)
        {
            // Operation already finished.
        }
    }

    [RelayCommand]
    private void ShowActivityLog()
    {
        IsFailuresTabSelected = false;
    }

    [RelayCommand]
    private void ShowFailures()
    {
        IsFailuresTabSelected = true;
    }

    [RelayCommand(CanExecute = nameof(HasFailures))]
    private async Task CopyFailuresAsync()
    {
        if (FailedAttachments.Count == 0)
        {
            return;
        }

        ErrorMessage = null;
        try
        {
            var sb = new StringBuilder();
            foreach (var failure in FailedAttachments)
            {
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.AppendLine($"{failure.FileName} — {failure.LocationText}");
                sb.AppendLine($"  Reason: {failure.Reason}");
                if (!string.IsNullOrWhiteSpace(failure.DownloadUrl))
                {
                    sb.AppendLine($"  URL: {failure.DownloadUrl}");
                }
            }

            await _platformService.CopyTextAsync(sb.ToString().TrimEnd());
            StatusMessage = $"Copied {FailedAttachments.Count} failed attachment(s) to clipboard.";
        }
        catch (Exception ex)
        {
            SurfaceError("Failed to copy failure details", ex);
        }
    }

    [RelayCommand]
    private void ClearLog()
    {
        ActivityLog.Clear();
        FilteredActivityLog.Clear();
    }

    [RelayCommand]
    private void DismissError()
    {
        ErrorMessage = null;
    }

    private bool CanModifyConfig() => !IsBusy;

    private bool CanOpenVault() => HasVaultPath;

    private bool CanInstallChromium() => !IsBusy && !IsCheckingChromium;

    private bool CanSignIn() => !IsBusy && HasValidUrl;

    private bool CanLoadCourses() => !IsBusy && HasValidUrl;

    private bool CanSelectCourses() => !IsBusy && Courses.Count > 0;

    private bool CanSyncSelected() => !IsBusy && HasValidUrl && HasVaultPath && SelectedCourseCount > 0;

    private async Task RunOperationAsync(
        string initialStatus,
        bool indeterminate,
        Func<IProgress<SyncProgress>, CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;
        IsProgressIndeterminate = indeterminate;
        ProgressValue = 0;
        StatusMessage = initialStatus;

        using var cts = new CancellationTokenSource();
        _operationCts = cts;
        CanCancel = true;

        var opId = ++_operationSequence;
        var acceptProgress = true;
        var progress = new DispatcherProgress(_uiDispatcher, value =>
        {
            if (!acceptProgress || opId != _operationSequence)
            {
                return;
            }

            HandleProgress(value);
        });

        try
        {
            await action(progress, cts.Token);
            acceptProgress = false;
        }
        catch (OperationCanceledException)
        {
            acceptProgress = false;
            StatusMessage = "Operation cancelled.";
            AppendLog(SyncProgressLevel.Warning, "Operation cancelled.");
        }
        catch (Exception ex) when (_browserSetupService.IsMissingBrowserError(ex))
        {
            acceptProgress = false;
            IsChromiumMissing = true;
            ChromiumStatusText = "Playwright Chromium browser is missing. Click 'Install Chromium' to download it.";
            StatusMessage = "Playwright Chromium browser is missing.";
            SurfaceError("Playwright Chromium browser is missing. Click 'Install Chromium' to install it.", ex);
        }
        catch (Exception ex)
        {
            acceptProgress = false;
            StatusMessage = "Operation failed.";
            SurfaceError(ex.Message, ex);
        }
        finally
        {
            acceptProgress = false;
            CanCancel = false;
            _operationCts = null;
            IsBusy = false;
            IsProgressIndeterminate = false;
            RefreshSessionStatus();
        }
    }

    private void HandleProgress(SyncProgress progress)
    {
        if (!string.IsNullOrWhiteSpace(progress.Message))
        {
            StatusMessage = progress.Message;
            AppendLog(progress.Level, progress.Message);
        }

        if (progress.Percentage is { } percentage)
        {
            IsProgressIndeterminate = false;
            ProgressValue = percentage;
        }
    }

    private void SetCourses(IReadOnlyList<CourseSummary> summaries)
    {
        foreach (var existing in Courses)
        {
            existing.PropertyChanged -= OnCourseItemPropertyChanged;
        }

        Courses.Clear();
        foreach (var summary in summaries)
        {
            var item = new CourseItemViewModel(summary.CourseId, summary.Title, summary.IsStarred, isSelected: true);
            item.PropertyChanged += OnCourseItemPropertyChanged;
            Courses.Add(item);
        }

        NotifyCourseCollectionStateChanged();
    }

    private void OnCourseItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CourseItemViewModel.IsSelected))
        {
            NotifyCourseSelectionStateChanged();
        }
    }

    private void NotifyCourseCollectionStateChanged()
    {
        OnPropertyChanged(nameof(HasCourses));
        SelectAllCoursesCommand.NotifyCanExecuteChanged();
        SelectNoCoursesCommand.NotifyCanExecuteChanged();
        NotifyCourseSelectionStateChanged();
    }

    private void NotifyCourseSelectionStateChanged()
    {
        OnPropertyChanged(nameof(SelectedCourseCount));
        OnPropertyChanged(nameof(SelectionSummaryText));
        SyncSelectedCommand.NotifyCanExecuteChanged();
    }

    private void SaveConfigInternal(bool announce)
    {
        var savedPath = _configService.Save(ItslearningUrl, ObsidianVaultPath);
        RefreshSessionStatus();

        if (announce)
        {
            StatusMessage = $"Configuration saved to {Path.GetFileName(savedPath)}.";
            AppendLog(SyncProgressLevel.Info, $"Saved configuration to '{savedPath}'.");
        }
    }

    private void SaveConfigQuietly()
    {
        try
        {
            SaveConfigInternal(announce: false);
        }
        catch
        {
            // Keep running if .env cannot be written; explicit SaveConfig surfaces errors.
        }
    }

    private void RefreshSessionStatus()
    {
        var status = _configService.GetSessionStatus();
        HasSavedSession = status.Exists && !status.IsCorrupt;
        SessionStatusText = status.IsCorrupt
            ? "Saved session corrupted (sign in again)"
            : status.Exists
                ? status.LastModifiedUtc.HasValue
                    ? $"Session saved (auth.json · {status.LastModifiedUtc.Value.ToLocalTime():g})"
                    : "Session saved (auth.json)"
                : "No saved session (auth.json missing)";
    }

    private void ResetSummary()
    {
        HasSummary = false;
        NotesCreatedCount = 0;
        NotesSkippedCount = 0;
        AttachmentsDownloadedCount = 0;
        AttachmentsSkippedCount = 0;
        AttachmentsFailedCount = 0;
        FailedAttachments.Clear();
        IsFailuresTabSelected = false;
        NotifyFailuresChanged();
    }

    private void ApplySummary(SyncResult result)
    {
        NotesCreatedCount = result.WriteSummary.CreatedFiles.Count;
        NotesSkippedCount = result.WriteSummary.SkippedFiles.Count;
        AttachmentsDownloadedCount = result.DownloadSummary?.DownloadedFiles.Count ?? 0;
        AttachmentsSkippedCount = result.DownloadSummary?.SkippedFiles.Count ?? 0;
        AttachmentsFailedCount = result.DownloadSummary?.FailedFiles.Count ?? 0;

        FailedAttachments.Clear();
        var details = result.DownloadSummary?.Failures;
        if (details is { Count: > 0 })
        {
            foreach (var failure in details)
            {
                FailedAttachments.Add(new FailedAttachmentItemViewModel(
                    failure.CourseTitle,
                    failure.LectureTitle,
                    failure.FileName,
                    failure.DownloadUrl,
                    failure.TargetPath,
                    failure.Reason,
                    OpenFailedAttachmentUrl));
            }
        }
        else if (result.DownloadSummary?.FailedFiles is { Count: > 0 } failedFiles)
        {
            foreach (var path in failedFiles)
            {
                FailedAttachments.Add(new FailedAttachmentItemViewModel(
                    string.Empty,
                    string.Empty,
                    Path.GetFileName(path),
                    string.Empty,
                    path,
                    "Download failed (see activity log for details).",
                    OpenFailedAttachmentUrl));
            }
        }

        NotifyFailuresChanged();
        if (HasFailures)
        {
            IsFailuresTabSelected = true;
        }

        HasSummary = true;
    }

    private void OpenFailedAttachmentUrl(string url)
    {
        ErrorMessage = null;
        try
        {
            _platformService.OpenUrl(url);
        }
        catch (Exception ex)
        {
            SurfaceError("Failed to open attachment URL", ex);
        }
    }

    private void NotifyFailuresChanged()
    {
        OnPropertyChanged(nameof(HasFailures));
        OnPropertyChanged(nameof(FailuresTabLabel));
        CopyFailuresCommand.NotifyCanExecuteChanged();
    }

    private void AppendLog(SyncProgressLevel level, string message)
    {
        if (ActivityLog.Count >= MaxActivityLogEntries)
        {
            var oldest = ActivityLog[0];
            ActivityLog.RemoveAt(0);
            if (FilteredActivityLog.Count > 0 && ReferenceEquals(FilteredActivityLog[0], oldest))
            {
                FilteredActivityLog.RemoveAt(0);
            }
        }

        var entry = new ActivityLogEntry(DateTimeOffset.Now, level, message);
        ActivityLog.Add(entry);
        if (ShouldIncludeInFilteredLog(entry))
        {
            FilteredActivityLog.Add(entry);
        }
    }

    private bool ShouldIncludeInFilteredLog(ActivityLogEntry entry) =>
        !ShowOnlyIssuesInLog || entry.Level is SyncProgressLevel.Warning or SyncProgressLevel.Error;

    private void RebuildFilteredLog()
    {
        FilteredActivityLog.Clear();
        foreach (var entry in ActivityLog)
        {
            if (ShouldIncludeInFilteredLog(entry))
            {
                FilteredActivityLog.Add(entry);
            }
        }
    }

    private void SurfaceError(string prefixOrMessage, Exception ex)
    {
        var message = string.Equals(prefixOrMessage, ex.Message, StringComparison.Ordinal)
            ? ex.Message
            : $"{prefixOrMessage}: {ex.Message}";
        ErrorMessage = message;
        AppendLog(SyncProgressLevel.Error, message);
    }

    partial void OnItslearningUrlChanged(string value)
    {
        OnPropertyChanged(nameof(HasValidUrl));
        SignInCommand.NotifyCanExecuteChanged();
        LoadCoursesCommand.NotifyCanExecuteChanged();
        SyncSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnObsidianVaultPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasVaultPath));
        OpenVaultCommand.NotifyCanExecuteChanged();
        SyncSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value)
    {
        SaveConfigCommand.NotifyCanExecuteChanged();
        BrowseVaultCommand.NotifyCanExecuteChanged();
        SignInCommand.NotifyCanExecuteChanged();
        InstallChromiumCommand.NotifyCanExecuteChanged();
        LoadCoursesCommand.NotifyCanExecuteChanged();
        SelectAllCoursesCommand.NotifyCanExecuteChanged();
        SelectNoCoursesCommand.NotifyCanExecuteChanged();
        SyncSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanCancelChanged(bool value)
    {
        CancelCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsCheckingChromiumChanged(bool value)
    {
        InstallChromiumCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsFailuresTabSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsActivityLogTabSelected));
    }

    partial void OnShowOnlyIssuesInLogChanged(bool value)
    {
        RebuildFilteredLog();
    }

    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
    }

    private sealed class DispatcherProgress : IProgress<SyncProgress>
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Action<SyncProgress> _handler;

        public DispatcherProgress(IUiDispatcher dispatcher, Action<SyncProgress> handler)
        {
            _dispatcher = dispatcher;
            _handler = handler;
        }

        public void Report(SyncProgress value)
        {
            _dispatcher.Post(() => _handler(value));
        }
    }
}
