using ItslearningDownloader.Configuration;
using ItslearningDownloader.Desktop.Services;
using ItslearningDownloader.Desktop.ViewModels;
using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void CommandStates_RespondToUrlVaultPathAndCourseSelection()
    {
        var config = new FakeConfigService(new AppConfig(string.Empty, string.Empty), sessionExists: false);
        var vm = CreateViewModel(configService: config);

        Assert.False(vm.HasValidUrl);
        Assert.False(vm.HasVaultPath);
        Assert.False(vm.SignInCommand.CanExecute(null));
        Assert.False(vm.LoadCoursesCommand.CanExecute(null));
        Assert.False(vm.OpenVaultCommand.CanExecute(null));
        Assert.False(vm.SyncSelectedCommand.CanExecute(null));
        Assert.False(vm.SelectAllCoursesCommand.CanExecute(null));
        Assert.False(vm.SelectNoCoursesCommand.CanExecute(null));
        Assert.False(vm.CancelCommand.CanExecute(null));

        vm.ItslearningUrl = "not-a-url";
        Assert.False(vm.HasValidUrl);
        Assert.False(vm.SignInCommand.CanExecute(null));
        Assert.False(vm.LoadCoursesCommand.CanExecute(null));

        vm.ItslearningUrl = "https://sdu.itslearning.com";
        Assert.True(vm.HasValidUrl);
        Assert.True(vm.SignInCommand.CanExecute(null));
        Assert.True(vm.LoadCoursesCommand.CanExecute(null));
        Assert.False(vm.SyncSelectedCommand.CanExecute(null));

        vm.ObsidianVaultPath = "/tmp/vault";
        Assert.True(vm.HasVaultPath);
        Assert.True(vm.OpenVaultCommand.CanExecute(null));
        Assert.False(vm.SyncSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task LoadCoursesAndSelectionCommands_UpdateCourseSelectionAndSyncCanExecute()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            CoursesToReturn =
            [
                new CourseSummary(101, "Algorithms", true),
                new CourseSummary(102, "Operating Systems", false)
            ]
        };
        var vm = CreateViewModel(configService: config, syncService: sync);
        vm.IncludeUnstarredCourses = true;

        await vm.LoadCoursesCommand.ExecuteAsync(null);

        Assert.True(sync.LastIncludeUnstarred);
        Assert.Equal(2, vm.Courses.Count);
        Assert.Equal(2, vm.SelectedCourseCount);
        Assert.Equal("2 of 2 selected", vm.SelectionSummaryText);
        Assert.True(vm.SelectAllCoursesCommand.CanExecute(null));
        Assert.True(vm.SelectNoCoursesCommand.CanExecute(null));
        Assert.True(vm.SyncSelectedCommand.CanExecute(null));

        vm.SelectNoCoursesCommand.Execute(null);
        Assert.Equal(0, vm.SelectedCourseCount);
        Assert.Equal("0 of 2 selected", vm.SelectionSummaryText);
        Assert.False(vm.SyncSelectedCommand.CanExecute(null));

        vm.Courses[1].IsSelected = true;
        Assert.Equal(1, vm.SelectedCourseCount);
        Assert.True(vm.SyncSelectedCommand.CanExecute(null));

        vm.SelectAllCoursesCommand.Execute(null);
        Assert.Equal(2, vm.SelectedCourseCount);
        Assert.True(vm.SyncSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task SyncSelectedCommand_ReportsProgressAndPopulatesSummaryBadges()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            CoursesToReturn =
            [
                new CourseSummary(10, "Course A", true),
                new CourseSummary(20, "Course B", true)
            ],
            SyncHandler = (_, _, _, selectedIds, downloadAttachments, progress, _) =>
            {
                Assert.Equal([10], selectedIds);
                Assert.True(downloadAttachments);

                progress?.Report(new SyncProgress("Fetching Course A...", 1, 2, SyncProgressLevel.Info, "Plans"));
                progress?.Report(new SyncProgress("Warning: Failed attachment", 2, 2, SyncProgressLevel.Warning, "Attachments"));

                var result = new SyncResult(
                    [new Course("Course A", [new Lecture("L1")])],
                    new WriteSummary(["/tmp/vault/Course A/L1/L1.md", "/tmp/vault/Course A/L2/L2.md"], ["/tmp/vault/Course A/L0/L0.md"]),
                    new AttachmentDownloadSummary(
                        ["/tmp/vault/Course A/L1/slides.pdf"],
                        ["/tmp/vault/Course A/L0/old.pdf", "/tmp/vault/Course A/L0/old2.pdf"],
                        ["/tmp/vault/Course A/L1/broken.pdf"]));

                return Task.FromResult(result);
            }
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);
        vm.Courses[1].IsSelected = false;

        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.False(vm.IsBusy);
        Assert.False(vm.IsProgressIndeterminate);
        Assert.Equal(100, vm.ProgressValue);
        Assert.True(vm.HasSummary);
        Assert.Equal(2, vm.NotesCreatedCount);
        Assert.Equal(1, vm.NotesSkippedCount);
        Assert.Equal(1, vm.AttachmentsDownloadedCount);
        Assert.Equal(2, vm.AttachmentsSkippedCount);
        Assert.Equal(1, vm.AttachmentsFailedCount);
        Assert.Contains(vm.ActivityLog, entry => entry.Message == "Fetching Course A..." && entry.Level == SyncProgressLevel.Info);
        Assert.Contains(vm.ActivityLog, entry => entry.Message == "Warning: Failed attachment" && entry.Level == SyncProgressLevel.Warning);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task SyncWithFailures_PopulatesFailedTab_SwitchesToIt_AndSupportsOpenAndCopy()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var platform = new FakePlatformService();
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(10, "Algorithms", true)],
            SyncHandler = (_, _, _, _, _, _, _) =>
            {
                var failedPath = "/tmp/vault/Algorithms/Lecture 1/slides.pdf";
                var failure = new FailedAttachment(
                    "Algorithms",
                    "Lecture 1",
                    "slides.pdf",
                    "https://sdu.itslearning.com/file/123",
                    failedPath,
                    "HTTP 403 Forbidden");

                var result = new SyncResult(
                    [new Course("Algorithms", [new Lecture("Lecture 1")])],
                    new WriteSummary(["/tmp/vault/Algorithms/Lecture 1/Lecture 1.md"], []),
                    new AttachmentDownloadSummary([], [], [failedPath], [failure]));

                return Task.FromResult(result);
            }
        };

        var vm = CreateViewModel(configService: config, platformService: platform, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);
        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.True(vm.HasFailures);
        Assert.True(vm.IsFailuresTabSelected);
        Assert.False(vm.IsActivityLogTabSelected);
        Assert.Equal("Failed (1)", vm.FailuresTabLabel);
        Assert.Contains("1 failed attachment(s)", vm.StatusMessage);
        Assert.True(vm.CopyFailuresCommand.CanExecute(null));

        var item = Assert.Single(vm.FailedAttachments);
        Assert.Equal("slides.pdf", item.FileName);
        Assert.Equal("Algorithms · Lecture 1", item.LocationText);
        Assert.Equal("HTTP 403 Forbidden", item.Reason);
        Assert.True(item.HasDownloadUrl);
        Assert.True(item.OpenUrlCommand.CanExecute(null));

        item.OpenUrlCommand.Execute(null);
        Assert.Equal("https://sdu.itslearning.com/file/123", platform.LastOpenedUrl);

        await vm.CopyFailuresCommand.ExecuteAsync(null);
        Assert.NotNull(platform.LastCopiedText);
        Assert.Contains("slides.pdf", platform.LastCopiedText);
        Assert.Contains("Algorithms · Lecture 1", platform.LastCopiedText);
        Assert.Contains("HTTP 403 Forbidden", platform.LastCopiedText);
        Assert.Contains("https://sdu.itslearning.com/file/123", platform.LastCopiedText);

        vm.ShowActivityLogCommand.Execute(null);
        Assert.False(vm.IsFailuresTabSelected);
        Assert.True(vm.IsActivityLogTabSelected);
    }

    [Fact]
    public async Task SyncWithoutFailures_DoesNotSwitchToFailuresTab_AndFallbackWorksWithoutDetails()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(10, "Algorithms", true)],
            SyncHandler = (_, _, _, _, _, _, _) => Task.FromResult(new SyncResult(
                [new Course("Algorithms", [new Lecture("L1")])],
                new WriteSummary(["/tmp/vault/Algorithms/L1/L1.md"], []),
                new AttachmentDownloadSummary(["/tmp/vault/Algorithms/L1/ok.pdf"], [], [])))
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);
        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.False(vm.HasFailures);
        Assert.False(vm.IsFailuresTabSelected);
        Assert.Equal("Failed", vm.FailuresTabLabel);
        Assert.False(vm.CopyFailuresCommand.CanExecute(null));

        sync.SyncHandler = (_, _, _, _, _, _, _) => Task.FromResult(new SyncResult(
            [new Course("Algorithms", [new Lecture("L1")])],
            new WriteSummary([], []),
            new AttachmentDownloadSummary([], [], ["/tmp/vault/Algorithms/L1/missing.pdf"])));

        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.True(vm.HasFailures);
        Assert.True(vm.IsFailuresTabSelected);
        var fallbackItem = Assert.Single(vm.FailedAttachments);
        Assert.Equal("missing.pdf", fallbackItem.FileName);
        Assert.False(fallbackItem.HasDownloadUrl);
        Assert.False(fallbackItem.OpenUrlCommand.CanExecute(null));
    }

    [Fact]
    public async Task ShowOnlyIssuesInLog_FiltersWarningsAndErrors_WithoutDroppingFullLog()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(1, "Algorithms", true)],
            SyncHandler = (_, _, _, _, _, progress, _) =>
            {
                progress?.Report(new SyncProgress("Step 1 info", 1, 2, SyncProgressLevel.Info));
                progress?.Report(new SyncProgress("Step 2 warning", 2, 2, SyncProgressLevel.Warning));
                return Task.FromResult(new SyncResult([], new WriteSummary([], []), null));
            }
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);
        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.Equal(vm.ActivityLog.Count, vm.FilteredActivityLog.Count);
        Assert.Contains(vm.FilteredActivityLog, e => e.Level == SyncProgressLevel.Info);

        vm.ShowOnlyIssuesInLog = true;
        Assert.NotEmpty(vm.FilteredActivityLog);
        Assert.All(vm.FilteredActivityLog, e => Assert.NotEqual(SyncProgressLevel.Info, e.Level));
        Assert.Contains(vm.FilteredActivityLog, e => e.Message == "Step 2 warning");

        vm.ShowOnlyIssuesInLog = false;
        Assert.Equal(vm.ActivityLog.Count, vm.FilteredActivityLog.Count);
    }

    [Fact]
    public async Task CancelCommand_CancelsRunningSyncAndResetsStateWithoutError()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCancellation = false;

        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(1, "Course 1", true)],
            SyncHandler = async (_, _, _, _, _, _, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    observedCancellation = true;
                    throw;
                }

                throw new InvalidOperationException("Unreachable");
            }
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);

        var syncTask = vm.SyncSelectedCommand.ExecuteAsync(null);
        await started.Task;

        Assert.True(vm.IsBusy);
        Assert.True(vm.CanCancel);
        Assert.True(vm.CancelCommand.CanExecute(null));
        Assert.False(vm.SyncSelectedCommand.CanExecute(null));

        vm.CancelCommand.Execute(null);
        await syncTask;

        Assert.True(observedCancellation);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancel);
        Assert.False(vm.HasError);
        Assert.Equal("Operation cancelled.", vm.StatusMessage);
        Assert.Contains(vm.ActivityLog, e => e.Message == "Operation cancelled." && e.Level == SyncProgressLevel.Warning);
    }

    [Fact]
    public async Task ConfigSavingAndFolderPicker_PersistUrlAndVaultPath()
    {
        var config = new FakeConfigService(new AppConfig("/initial/vault", "https://initial.itslearning.com"));
        var platform = new FakePlatformService { PickedFolder = "/picked/vault" };
        var sync = new FakeSyncService();

        var vm = CreateViewModel(configService: config, platformService: platform, syncService: sync);

        vm.ItslearningUrl = "https://sdu.itslearning.com";
        vm.ObsidianVaultPath = "/edited/vault";
        vm.SaveConfigCommand.Execute(null);

        Assert.Equal(1, config.SaveCallCount);
        Assert.Equal("https://sdu.itslearning.com", config.LastSavedUrl);
        Assert.Equal("/edited/vault", config.LastSavedVault);

        await vm.BrowseVaultCommand.ExecuteAsync(null);

        Assert.Equal("/picked/vault", vm.ObsidianVaultPath);
        Assert.Equal(2, config.SaveCallCount);
        Assert.Equal("/picked/vault", config.LastSavedVault);

        vm.OpenVaultCommand.Execute(null);
        Assert.Equal("/picked/vault", platform.LastOpenedFolder);

        await vm.SignInCommand.ExecuteAsync(null);
        Assert.Equal(3, config.SaveCallCount);
        Assert.True(vm.HasSavedSession);
    }

    [Fact]
    public async Task MissingChromium_IsDetectedOnInitializeAndOperationFailure_AndInstallClearsBanner()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var browserSetup = new FakeBrowserSetupService { IsInstalled = false };
        var sync = new FakeSyncService
        {
            SignInHandler = (_, _, _, _) => throw new InvalidOperationException("Executable doesn't exist")
        };

        var vm = CreateViewModel(
            configService: config,
            browserSetupService: browserSetup,
            syncService: sync);

        await vm.InitializeAsync();
        Assert.True(vm.IsChromiumMissing);
        Assert.Contains("Install Chromium", vm.ChromiumStatusText);

        await vm.SignInCommand.ExecuteAsync(null);
        Assert.True(vm.IsChromiumMissing);
        Assert.True(vm.HasError);

        await vm.InstallChromiumCommand.ExecuteAsync(null);
        Assert.True(browserSetup.InstallCalled);
        Assert.False(vm.IsChromiumMissing);
        Assert.False(vm.HasError);
        Assert.Equal("Playwright Chromium installed.", vm.StatusMessage);
    }

    [Fact]
    public async Task Errors_AreSurfacedCleanlyAndCanBeDismissedAndLogCleared()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            FetchCoursesHandler = (_, _, _, _, _) => throw new InvalidOperationException("Network timeout")
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        Assert.Equal("Network timeout", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        Assert.Contains(vm.ActivityLog, e => e.Level == SyncProgressLevel.Error && e.Message == "Network timeout");

        vm.DismissErrorCommand.Execute(null);
        Assert.False(vm.HasError);

        vm.ClearLogCommand.Execute(null);
        Assert.Empty(vm.ActivityLog);
    }

    [Fact]
    public async Task StaleQueuedProgressUpdates_DoNotOverwriteFinalCompletionStatus()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var queuedDispatcher = new QueuedUiDispatcher();
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(1, "Algorithms", true)],
            SyncHandler = (_, _, _, _, _, progress, _) =>
            {
                progress?.Report(new SyncProgress("In-flight attachment...", 1, 2, SyncProgressLevel.Info, "Attachments"));
                return Task.FromResult(new SyncResult(
                    [new Course("Algorithms", [new Lecture("L1")])],
                    new WriteSummary(["/tmp/vault/Algorithms/L1/L1.md"], []),
                    new AttachmentDownloadSummary(["/tmp/vault/Algorithms/L1/a.pdf"], [], [])));
            }
        };
        sync.LinkConfig(config);

        var vm = new MainWindowViewModel(
            config,
            new FakePlatformService(),
            new FakeBrowserSetupService(),
            sync,
            queuedDispatcher);

        await vm.LoadCoursesCommand.ExecuteAsync(null);
        queuedDispatcher.Flush();

        await vm.SyncSelectedCommand.ExecuteAsync(null);
        var finalStatus = vm.StatusMessage;
        var finalProgress = vm.ProgressValue;

        // Flush any queued progress actions after SyncSelectedCommand finished.
        queuedDispatcher.Flush();

        Assert.Equal(finalStatus, vm.StatusMessage);
        Assert.Equal(finalProgress, vm.ProgressValue);
    }

    [Fact]
    public void CorruptSessionStatus_MarksSessionUnavailableWithCorruptedMessage()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"), sessionExists: false, isCorrupt: true);
        var vm = CreateViewModel(configService: config);

        Assert.False(vm.HasSavedSession);
        Assert.Contains("corrupted", vm.SessionStatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ActivityLog_IsBoundedToMaxEntries()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(1, "Algorithms", true)],
            SyncHandler = (_, _, _, _, _, progress, _) =>
            {
                for (var i = 0; i < MainWindowViewModel.MaxActivityLogEntries + 150; i++)
                {
                    progress?.Report(new SyncProgress($"Message {i}", i + 1, MainWindowViewModel.MaxActivityLogEntries + 150));
                }

                return Task.FromResult(new SyncResult([], new WriteSummary([], []), null));
            }
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);
        await vm.SyncSelectedCommand.ExecuteAsync(null);

        Assert.Equal(MainWindowViewModel.MaxActivityLogEntries, vm.ActivityLog.Count);
        Assert.Equal(MainWindowViewModel.MaxActivityLogEntries, vm.FilteredActivityLog.Count);
    }

    [Fact]
    public async Task CancelCurrentOperation_CancelsInFlightSync()
    {
        var config = new FakeConfigService(new AppConfig("/tmp/vault", "https://sdu.itslearning.com"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sync = new FakeSyncService
        {
            CoursesToReturn = [new CourseSummary(1, "Algorithms", true)],
            SyncHandler = async (_, _, _, _, _, _, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                throw new InvalidOperationException("Unreachable");
            }
        };

        var vm = CreateViewModel(configService: config, syncService: sync);
        await vm.LoadCoursesCommand.ExecuteAsync(null);

        var task = vm.SyncSelectedCommand.ExecuteAsync(null);
        await started.Task;

        vm.CancelCurrentOperation();
        await task;

        Assert.False(vm.IsBusy);
        Assert.Equal("Operation cancelled.", vm.StatusMessage);
    }

    [Fact]
    public void AvaloniaPlatformService_ToFileUri_EscapesSpecialCharacters()
    {
        var path = Path.Combine(Path.GetTempPath(), "Vault #1?2026%Test");

        var uri = AvaloniaPlatformService.ToFileUri(path);

        Assert.Equal(Uri.UriSchemeFile, uri.Scheme);
        Assert.Equal(Path.GetFullPath(path), uri.LocalPath);
    }

    private static MainWindowViewModel CreateViewModel(
        FakeConfigService? configService = null,
        FakePlatformService? platformService = null,
        FakeBrowserSetupService? browserSetupService = null,
        FakeSyncService? syncService = null)
    {
        var resolvedConfig = configService ?? new FakeConfigService(new AppConfig(string.Empty, string.Empty));
        var resolvedSync = syncService ?? new FakeSyncService();
        resolvedSync.LinkConfig(resolvedConfig);

        return new MainWindowViewModel(
            resolvedConfig,
            platformService ?? new FakePlatformService(),
            browserSetupService ?? new FakeBrowserSetupService(),
            resolvedSync,
            new ImmediateUiDispatcher());
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class QueuedUiDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _queue = new();

        public void Post(Action action) => _queue.Enqueue(action);

        public void Flush()
        {
            while (_queue.Count > 0)
            {
                _queue.Dequeue()();
            }
        }
    }

    private sealed class FakeConfigService : IConfigService
    {
        private AppConfig _config;
        private bool _sessionExists;
        private bool _isCorrupt;

        public FakeConfigService(AppConfig initialConfig, bool sessionExists = false, bool isCorrupt = false)
        {
            _config = initialConfig;
            _sessionExists = sessionExists;
            _isCorrupt = isCorrupt;
        }

        public int SaveCallCount { get; private set; }
        public string? LastSavedUrl { get; private set; }
        public string? LastSavedVault { get; private set; }

        public AppConfig Load() => _config;

        public string Save(string? itslearningUrl, string? obsidianVaultPath)
        {
            SaveCallCount++;
            LastSavedUrl = itslearningUrl;
            LastSavedVault = obsidianVaultPath;
            _config = new AppConfig(obsidianVaultPath ?? string.Empty, itslearningUrl ?? string.Empty);
            return "/tmp/test/.env";
        }

        public void SetSessionExists(bool exists)
        {
            _sessionExists = exists;
            _isCorrupt = false;
        }

        public SessionStatus GetSessionStatus()
            => new(_sessionExists, "/tmp/test/auth.json", _sessionExists ? DateTimeOffset.UtcNow : null, _isCorrupt);
    }

    private sealed class FakePlatformService : IPlatformService
    {
        public string? PickedFolder { get; set; }
        public string? LastOpenedFolder { get; private set; }
        public string? LastOpenedUrl { get; private set; }
        public string? LastCopiedText { get; private set; }

        public Task<string?> PickFolderAsync(string title, string? suggestedStartPath = null)
            => Task.FromResult(PickedFolder);

        public void OpenFolder(string path)
            => LastOpenedFolder = path;

        public void OpenUrl(string url)
            => LastOpenedUrl = url;

        public Task CopyTextAsync(string text)
        {
            LastCopiedText = text;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeBrowserSetupService : IBrowserSetupService
    {
        public bool IsInstalled { get; set; } = true;
        public bool InstallCalled { get; private set; }

        public Task<bool> IsChromiumInstalledAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(IsInstalled);

        public Task InstallChromiumAsync(IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            InstallCalled = true;
            IsInstalled = true;
            progress?.Report(new SyncProgress("Installed Chromium.", Stage: "Playwright"));
            return Task.CompletedTask;
        }

        public bool IsMissingBrowserError(Exception exception)
            => exception.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeSyncService : ISyncService
    {
        public IReadOnlyList<CourseSummary> CoursesToReturn { get; set; } = [];
        public bool LastIncludeUnstarred { get; private set; }

        public Func<string, string, IProgress<SyncProgress>?, CancellationToken, Task<string>>? SignInHandler { get; set; }
        public Func<string, string, bool, IProgress<SyncProgress>?, CancellationToken, Task<IReadOnlyList<CourseSummary>>>? FetchCoursesHandler { get; set; }
        public Func<string, string, string, IReadOnlyList<int>, bool, IProgress<SyncProgress>?, CancellationToken, Task<SyncResult>>? SyncHandler { get; set; }

        private FakeConfigService? _linkedConfig;

        public FakeSyncService() { }

        public void LinkConfig(FakeConfigService config) => _linkedConfig = config;

        public async Task<string> SignInAsync(
            string itslearningUrl,
            string authFilePath,
            IProgress<SyncProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (SignInHandler is not null)
            {
                return await SignInHandler(itslearningUrl, authFilePath, progress, cancellationToken);
            }

            _linkedConfig?.SetSessionExists(true);
            return authFilePath;
        }

        public Task<IReadOnlyList<CourseSummary>> FetchCourseListAsync(
            string itslearningUrl,
            string authFilePath,
            bool includeUnstarred,
            IProgress<SyncProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastIncludeUnstarred = includeUnstarred;
            if (FetchCoursesHandler is not null)
            {
                return FetchCoursesHandler(itslearningUrl, authFilePath, includeUnstarred, progress, cancellationToken);
            }

            return Task.FromResult(CoursesToReturn);
        }

        public Task<SyncResult> SyncCoursesAsync(
            string itslearningUrl,
            string authFilePath,
            string vaultPath,
            IReadOnlyList<int> selectedCourseIds,
            bool downloadAttachments,
            IProgress<SyncProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (SyncHandler is not null)
            {
                return SyncHandler(itslearningUrl, authFilePath, vaultPath, selectedCourseIds, downloadAttachments, progress, cancellationToken);
            }

            return Task.FromResult(new SyncResult([], new WriteSummary([], []), null));
        }
    }
}
