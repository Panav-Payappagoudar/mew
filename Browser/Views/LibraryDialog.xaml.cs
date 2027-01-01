using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Browser.Core.Storage;
using Browser.Downloads;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Browser.Views;

public sealed partial class LibraryDialog : ContentDialog
{
    public sealed class LibraryItemRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Section { get; init; } = string.Empty;
        public bool IsGroupHeader { get; init; }
        public string HeaderText { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        private string _subtitle = string.Empty;
        public string Subtitle
        {
            get => _subtitle;
            set
            {
                if (_subtitle != value)
                {
                    _subtitle = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subtitle)));
                }
            }
        }
        public string? Url { get; init; }
        public string FullTooltip => string.IsNullOrWhiteSpace(Url) ? $"{Title}\n{Subtitle}" : $"{Title}\n{Url}";
        public BookmarkEntry? Bookmark { get; init; }
        public long? HistoryId { get; init; }
        public DownloadItemViewModel? Download { get; init; }

        public void NotifyDownloadVisualsChanged()
        {
            if (Download is null) return;
            _subtitle = Download.StatusText;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subtitle)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpenDownloadVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PauseVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResumeVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CancelVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RetryVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DownloadProgressVisibility)));
        }

        public Visibility HeaderVisibility => IsGroupHeader ? Visibility.Visible : Visibility.Collapsed;
        public Visibility RowVisibility => IsGroupHeader ? Visibility.Collapsed : Visibility.Visible;
        public Visibility EditVisibility => !IsGroupHeader && Bookmark is not null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility DeleteVisibility => !IsGroupHeader && Download is null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility FolderVisibility => !IsGroupHeader && Download is not null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility OpenDownloadVisibility => !IsGroupHeader && Download is { IsCompleted: true } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PauseVisibility => !IsGroupHeader && Download is { CanPause: true } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ResumeVisibility => !IsGroupHeader && Download is { CanResume: true } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CancelVisibility => !IsGroupHeader && Download is { CanCancel: true } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility RetryVisibility => !IsGroupHeader && Download is { CanRetry: true } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility DownloadProgressVisibility => !IsGroupHeader && Download is { IsInProgress: true } or { IsPaused: true }
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private readonly BookmarkStore _bookmarks;
    private readonly HistoryStore _history;
    private readonly DownloadManagerService _downloads;
    private readonly Action<string> _openUrlCallback;
    private readonly Func<string, Task>? _retryDownloadCallback;
    private readonly Action? _onBookmarksChangedCallback;
    private readonly IntPtr _ownerHwnd;
    private readonly bool _isPrivateWindow;
    private readonly List<(DownloadItemViewModel Item, PropertyChangedEventHandler Handler)> _hookedDownloadRows = [];
    private bool _isLiveDownloadsHooked;
    private IReadOnlyList<DetectedChromiumProfile> _detectedBrowserProfiles = [];
    private string _activeSection;
    private string _selectedFolder = "All Folders";
    private bool _suppressFolderChange;
    private bool _editorIsFolderOnly;
    private Guid? _editingBookmarkId;
    private DownloadItemViewModel? _pendingExecutableDownload;

    public LibraryDialog(
        BookmarkStore bookmarks,
        HistoryStore history,
        DownloadManagerService downloads,
        Action<string> openUrlCallback,
        string initialSection = "bookmarks",
        bool isPrivateWindow = false,
        Func<string, Task>? retryDownloadCallback = null,
        Action? onBookmarksChangedCallback = null,
        IntPtr ownerHwnd = default)
    {
        _bookmarks = bookmarks;
        _history = history;
        _downloads = downloads;
        _openUrlCallback = openUrlCallback;
        _activeSection = initialSection;
        _isPrivateWindow = isPrivateWindow;
        _retryDownloadCallback = retryDownloadCallback;
        _onBookmarksChangedCallback = onBookmarksChangedCallback;
        _ownerHwnd = ownerHwnd;

        InitializeComponent();
        Closed += (_, _) => UnhookLiveDownloadUpdates();
        RefreshFolderDropdown();
        RefreshSectionUI();
    }

    private void UnhookLiveDownloadUpdates()
    {
        if (_isLiveDownloadsHooked)
        {
            _downloads.Downloads.CollectionChanged -= OnDownloadsCollectionChanged;
            _isLiveDownloadsHooked = false;
        }
        foreach (var (item, handler) in _hookedDownloadRows)
        {
            item.PropertyChanged -= handler;
        }
        _hookedDownloadRows.Clear();
    }

    private void OnDownloadsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_activeSection != "downloads") return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_activeSection == "downloads")
            {
                RefreshSectionUI();
            }
        });
    }

    private void RefreshFolderDropdown()
    {
        _suppressFolderChange = true;
        try
        {
            BookmarkFolderCombo.Items.Clear();
            BookmarkFolderCombo.Items.Add("All Folders");
            foreach (var f in _bookmarks.GetFolders())
            {
                BookmarkFolderCombo.Items.Add(f);
            }

            BookmarkFolderCombo.SelectedItem = BookmarkFolderCombo.Items.Contains(_selectedFolder)
                ? _selectedFolder
                : "All Folders";
            _selectedFolder = BookmarkFolderCombo.SelectedItem?.ToString() ?? "All Folders";
        }
        finally
        {
            _suppressFolderChange = false;
        }
    }

    private void RefreshSectionUI()
    {
        BookmarksTabBtn.IsChecked = _activeSection == "bookmarks";
        HistoryTabBtn.IsChecked = _activeSection == "history";
        DownloadsTabBtn.IsChecked = _activeSection == "downloads";

        BookmarksToolsBar.Visibility = _activeSection == "bookmarks" ? Visibility.Visible : Visibility.Collapsed;
        HistoryToolsBar.Visibility = _activeSection == "history" ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.Visibility = _activeSection == "downloads" ? Visibility.Collapsed : Visibility.Visible;
        ClearSectionBtn.Visibility = _activeSection == "bookmarks" ? Visibility.Collapsed : Visibility.Visible;
        if (_activeSection != "bookmarks")
        {
            InlineEditorPanel.Visibility = Visibility.Collapsed;
        }
        if (_activeSection != "downloads")
        {
            ExecWarningBar.IsOpen = false;
        }

        UnhookLiveDownloadUpdates();

        var rows = new List<LibraryItemRow>();
        var q = SearchBox.Text;

        if (_activeSection == "bookmarks")
        {
            foreach (var b in _bookmarks.GetAll(q, _selectedFolder))
            {
                var barTag = b.ShowOnBar ? " · Bar" : string.Empty;
                rows.Add(new LibraryItemRow
                {
                    Section = "bookmarks",
                    Title = b.Title,
                    Subtitle = $"[{b.Folder}{barTag}]  {b.Url}",
                    Url = b.Url,
                    Bookmark = b
                });
            }
        }
        else if (_activeSection == "history")
        {
            string? lastBucket = null;
            foreach (var h in _history.Search(q, 200))
            {
                var bucket = HistoryStore.GetDateBucketLabel(h.LastVisitedUtc);
                if (!string.Equals(bucket, lastBucket, StringComparison.Ordinal))
                {
                    lastBucket = bucket;
                    rows.Add(new LibraryItemRow
                    {
                        Section = "history",
                        IsGroupHeader = true,
                        HeaderText = bucket
                    });
                }

                var timeText = h.LastVisitedUtc.ToLocalTime().ToString("t");
                rows.Add(new LibraryItemRow
                {
                    Section = "history",
                    Title = h.Title,
                    Subtitle = $"{timeText} · {h.Url} · {h.VisitCount} visit{(h.VisitCount == 1 ? "" : "s")}",
                    Url = h.Url,
                    HistoryId = h.Id
                });
            }
        }
        else
        {
            _downloads.Downloads.CollectionChanged += OnDownloadsCollectionChanged;
            _isLiveDownloadsHooked = true;
            foreach (var d in _downloads.Downloads)
            {
                if (d.IsPrivate && !_isPrivateWindow) continue;
                var row = new LibraryItemRow
                {
                    Section = "downloads",
                    Title = d.FileName,
                    Subtitle = d.StatusText,
                    Url = d.Url,
                    Download = d
                };
                PropertyChangedEventHandler handler = (_, _) => DispatcherQueue.TryEnqueue(row.NotifyDownloadVisualsChanged);
                d.PropertyChanged += handler;
                _hookedDownloadRows.Add((d, handler));
                rows.Add(row);
            }
        }

        ItemsList.ItemsSource = rows;
        if (rows.Count == 0)
        {
            EmptyStateText.Text = _activeSection switch
            {
                "bookmarks" => string.IsNullOrWhiteSpace(q) ? "No bookmarks in this folder." : "No bookmarks match your filter.",
                "history" => string.IsNullOrWhiteSpace(q) ? "No browsing history recorded yet." : "No history entries match your filter.",
                _ => "No downloads yet."
            };
            EmptyStateText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyStateText.Visibility = Visibility.Collapsed;
        }
    }

    private void SectionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string section })
        {
            _activeSection = section;
            StatusInfoBar.IsOpen = false;
            RefreshSectionUI();
        }
    }

    private void BookmarkFolderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFolderChange) return;
        _selectedFolder = BookmarkFolderCombo.SelectedItem?.ToString() ?? "All Folders";
        RefreshSectionUI();
    }

    private void AddBookmarkBtn_Click(object sender, RoutedEventArgs e)
    {
        _editorIsFolderOnly = false;
        _editingBookmarkId = null;
        InlineEditorHeader.Text = "Add Bookmark";
        EditorTitleBox.Visibility = Visibility.Visible;
        EditorUrlBox.Visibility = Visibility.Visible;
        EditorBarCheck.Visibility = Visibility.Visible;
        EditorTitleBox.Text = string.Empty;
        EditorUrlBox.Text = "https://";
        EditorFolderBox.Text = _selectedFolder == "All Folders" ? "Bookmarks" : _selectedFolder;
        EditorBarCheck.IsChecked = string.Equals(EditorFolderBox.Text, "Bookmarks Bar", StringComparison.OrdinalIgnoreCase);
        InlineEditorPanel.Visibility = Visibility.Visible;
    }

    private void NewFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        _editorIsFolderOnly = true;
        _editingBookmarkId = null;
        InlineEditorHeader.Text = "Create Folder (use '/' for nested subfolders)";
        EditorTitleBox.Visibility = Visibility.Collapsed;
        EditorUrlBox.Visibility = Visibility.Collapsed;
        EditorBarCheck.Visibility = Visibility.Collapsed;
        EditorFolderBox.Text = _selectedFolder == "All Folders" ? "Bookmarks/Subfolder" : $"{_selectedFolder}/Subfolder";
        InlineEditorPanel.Visibility = Visibility.Visible;
    }

    private void EditBookmark_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryItemRow { Bookmark: { } bm } }) return;
        _editorIsFolderOnly = false;
        _editingBookmarkId = bm.Id;
        InlineEditorHeader.Text = "Edit Bookmark";
        EditorTitleBox.Visibility = Visibility.Visible;
        EditorUrlBox.Visibility = Visibility.Visible;
        EditorBarCheck.Visibility = Visibility.Visible;
        EditorTitleBox.Text = bm.Title;
        EditorUrlBox.Text = bm.Url;
        EditorFolderBox.Text = bm.Folder;
        EditorBarCheck.IsChecked = bm.ShowOnBar;
        InlineEditorPanel.Visibility = Visibility.Visible;
    }

    private void InlineEditorCancel_Click(object sender, RoutedEventArgs e)
        => InlineEditorPanel.Visibility = Visibility.Collapsed;

    private void InlineEditorSave_Click(object sender, RoutedEventArgs e)
    {
        var folder = string.IsNullOrWhiteSpace(EditorFolderBox.Text) ? "Bookmarks" : EditorFolderBox.Text.Trim();
        if (_editorIsFolderOnly)
        {
            _bookmarks.CreateFolder(folder);
            _selectedFolder = folder;
            InlineEditorPanel.Visibility = Visibility.Collapsed;
            RefreshFolderDropdown();
            RefreshSectionUI();
            return;
        }

        var url = EditorUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
            parsed.Scheme is not ("http" or "https" or "file"))
        {
            StatusInfoBar.Severity = InfoBarSeverity.Warning;
            StatusInfoBar.Message = "Enter a valid http:// or https:// URL.";
            StatusInfoBar.IsOpen = true;
            return;
        }

        var title = string.IsNullOrWhiteSpace(EditorTitleBox.Text) ? url : EditorTitleBox.Text.Trim();
        bool showOnBar = EditorBarCheck.IsChecked == true;
        if (_editingBookmarkId is { } id)
        {
            _bookmarks.UpdateBookmark(id, title, url, folder, showOnBar);
        }
        else
        {
            _bookmarks.Upsert(title, url, folder, showOnBar: showOnBar);
        }

        InlineEditorPanel.Visibility = Visibility.Collapsed;
        RefreshFolderDropdown();
        RefreshSectionUI();
        _onBookmarksChangedCallback?.Invoke();
    }

    private async void ImportHtmlBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_ownerHwnd == IntPtr.Zero) return;
        try
        {
            var picker = new FileOpenPicker { ViewMode = PickerViewMode.List };
            picker.FileTypeFilter.Add(".html");
            picker.FileTypeFilter.Add(".htm");
            InitializeWithWindow.Initialize(picker, _ownerHwnd);
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var html = await File.ReadAllTextAsync(file.Path);
            int count = _bookmarks.ImportFromHtml(html);
            RefreshFolderDropdown();
            RefreshSectionUI();
            _onBookmarksChangedCallback?.Invoke();

            StatusInfoBar.Severity = InfoBarSeverity.Success;
            StatusInfoBar.Message = $"Imported {count} bookmark{(count == 1 ? "" : "s")} from HTML.";
            StatusInfoBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            StatusInfoBar.Severity = InfoBarSeverity.Error;
            StatusInfoBar.Message = $"Import failed: {ex.Message}";
            StatusInfoBar.IsOpen = true;
        }
    }

    private async void ExportHtmlBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_ownerHwnd == IntPtr.Zero) return;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = "mew_bookmarks"
            };
            picker.FileTypeChoices.Add("Netscape Bookmarks HTML", [".html"]);
            InitializeWithWindow.Initialize(picker, _ownerHwnd);
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var html = _bookmarks.ExportToHtml();
            await File.WriteAllTextAsync(file.Path, html);
            StatusInfoBar.Severity = InfoBarSeverity.Success;
            StatusInfoBar.Message = $"Exported bookmarks to {file.Name}.";
            StatusInfoBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            StatusInfoBar.Severity = InfoBarSeverity.Error;
            StatusInfoBar.Message = $"Export failed: {ex.Message}";
            StatusInfoBar.IsOpen = true;
        }
    }

    private void DedupBookmarksBtn_Click(object sender, RoutedEventArgs e)
    {
        int removed = _bookmarks.RemoveDuplicates();
        RefreshSectionUI();
        _onBookmarksChangedCallback?.Invoke();
        StatusInfoBar.Severity = InfoBarSeverity.Informational;
        StatusInfoBar.Message = removed == 0
            ? "No duplicate bookmarks found."
            : $"Removed {removed} duplicate bookmark{(removed == 1 ? "" : "s")}.";
        StatusInfoBar.IsOpen = true;
    }

    private void BrowserImportToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        InlineEditorPanel.Visibility = Visibility.Collapsed;
        if (BrowserImportPanel.Visibility == Visibility.Visible)
        {
            BrowserImportPanel.Visibility = Visibility.Collapsed;
            return;
        }

        _detectedBrowserProfiles = ChromiumProfileImporter.DetectAvailableProfiles();
        BrowserImportProfileCombo.Items.Clear();

        if (_detectedBrowserProfiles.Count == 0)
        {
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.Message = "No Chrome or Microsoft Edge profiles found in %LOCALAPPDATA%.";
            StatusInfoBar.IsOpen = true;
            return;
        }

        foreach (var prof in _detectedBrowserProfiles)
        {
            BrowserImportProfileCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{prof.BrowserName} ({prof.ProfileDirectoryName})",
                Tag = prof.ProfilePath
            });
        }

        BrowserImportProfileCombo.SelectedIndex = 0;
        BrowserImportPanel.Visibility = Visibility.Visible;
    }

    private void BrowserImportCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        BrowserImportPanel.Visibility = Visibility.Collapsed;
    }

    private void RunBrowserImportBtn_Click(object sender, RoutedEventArgs e)
    {
        if (BrowserImportProfileCombo.SelectedIndex < 0 ||
            BrowserImportProfileCombo.SelectedIndex >= _detectedBrowserProfiles.Count)
        {
            return;
        }

        var prof = _detectedBrowserProfiles[BrowserImportProfileCombo.SelectedIndex];
        bool doBm = ImportBrowserBookmarksCheck.IsChecked == true;
        bool doHist = ImportBrowserHistoryCheck.IsChecked == true && !_isPrivateWindow;

        var summary = ChromiumProfileImporter.ImportFromProfileDirectory(
            prof.BrowserName,
            prof.ProfileDirectoryName,
            prof.ProfilePath,
            _bookmarks,
            _history,
            importBookmarks: doBm,
            importHistory: doHist);

        BrowserImportPanel.Visibility = Visibility.Collapsed;
        RefreshFolderDropdown();
        RefreshSectionUI();
        _onBookmarksChangedCallback?.Invoke();

        StatusInfoBar.Severity = InfoBarSeverity.Success;
        StatusInfoBar.Message = $"Imported {summary.BookmarksImported} bookmark(s) and {summary.HistoryImported} history entry/entries from {summary.BrowserName} ({summary.ProfileDirectoryName}).";
        StatusInfoBar.IsOpen = true;
    }

    private void ClearHistoryRangeBtn_Click(object sender, RoutedEventArgs e)
    {
        var tag = (HistoryRangeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "1h";
        var now = DateTimeOffset.UtcNow;
        if (tag == "all")
        {
            _history.ClearAll();
        }
        else
        {
            var cutoff = tag switch
            {
                "1h" => now.AddHours(-1),
                "24h" => now.AddHours(-24),
                "7d" => now.AddDays(-7),
                "4w" => now.AddDays(-28),
                _ => now.AddHours(-1)
            };
            _history.DeleteSince(cutoff);
        }
        RefreshSectionUI();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshSectionUI();

    private void ItemsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryItemRow row || row.IsGroupHeader) return;
        if (row.Download is { } dl)
        {
            if (dl.IsCompleted)
            {
                OpenDownloadWithSafetyCheck(dl);
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(row.Url))
        {
            Hide();
            _openUrlCallback(row.Url);
        }
    }

    private void PauseDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } })
        {
            _downloads.PauseDownload(dl);
            RefreshSectionUI();
        }
    }

    private void ResumeDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } })
        {
            _downloads.ResumeDownload(dl);
            RefreshSectionUI();
        }
    }

    private void CancelDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } })
        {
            _downloads.CancelDownload(dl);
            RefreshSectionUI();
        }
    }

    private async void RetryDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } } &&
            _retryDownloadCallback is not null)
        {
            if (dl.Url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ||
                dl.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                StatusInfoBar.Severity = InfoBarSeverity.Informational;
                StatusInfoBar.Title = "Cannot retry temporary in-page download";
                StatusInfoBar.Message = "Blob and data downloads are tied to the page session that generated them. Trigger the download again from the source website.";
                StatusInfoBar.IsOpen = true;
                return;
            }
            Hide();
            await _retryDownloadCallback(dl.Url);
        }
    }

    private void OpenDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } })
        {
            OpenDownloadWithSafetyCheck(dl);
        }
    }

    private void OpenDownloadWithSafetyCheck(DownloadItemViewModel dl)
    {
        if (DownloadManagerService.IsPotentiallyExecutable(dl.FilePath))
        {
            _pendingExecutableDownload = dl;
            ExecWarningBar.Message = $"\"{dl.FileName}\" is an executable or script file. Only open files from sources you trust.";
            ExecWarningBar.IsOpen = true;
            return;
        }
        DownloadManagerService.OpenDownloadedFile(dl);
    }

    private void ConfirmOpenExecutable_Click(object sender, RoutedEventArgs e)
    {
        ExecWarningBar.IsOpen = false;
        if (_pendingExecutableDownload is { } dl)
        {
            _pendingExecutableDownload = null;
            DownloadManagerService.OpenDownloadedFile(dl);
        }
    }

    private void SecondaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryItemRow { Download: { } dl } })
        {
            DownloadManagerService.ShowInFolder(dl);
        }
    }

    private void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryItemRow row }) return;
        if (row.Bookmark is { } bm)
        {
            _bookmarks.RemoveById(bm.Id);
            _onBookmarksChangedCallback?.Invoke();
        }
        if (row.HistoryId is { } hid) _history.DeleteEntry(hid);
        RefreshSectionUI();
    }

    private void ClearSectionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSection == "history") _history.ClearAll();
        else if (_activeSection == "downloads") _downloads.ClearHistory();
        RefreshSectionUI();
    }

    private void LibraryRow_RightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LibraryItemRow { IsGroupHeader: false } row } fe) return;
        e.Handled = true;
        var flyout = new MenuFlyout();

        if (!string.IsNullOrWhiteSpace(row.Url))
        {
            var openItem = new MenuFlyoutItem { Text = "Open Page", Icon = new FontIcon { Glyph = "\uE8A7" } };
            openItem.Click += (_, _) =>
            {
                Hide();
                _openUrlCallback(row.Url);
            };
            flyout.Items.Add(openItem);

            var copyUrlItem = new MenuFlyoutItem { Text = "Copy Full URL", Icon = new FontIcon { Glyph = "\uE8C8" } };
            copyUrlItem.Click += (_, _) =>
            {
                var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                pkg.SetText(row.Url);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
                StatusInfoBar.Severity = InfoBarSeverity.Success;
                StatusInfoBar.Title = "URL copied";
                StatusInfoBar.Message = row.Url;
                StatusInfoBar.IsOpen = true;
            };
            flyout.Items.Add(copyUrlItem);
        }

        var detailsItem = new MenuFlyoutItem { Text = "View Full Details", Icon = new FontIcon { Glyph = "\uE946" } };
        detailsItem.Click += (_, _) =>
        {
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.Title = row.Title;
            StatusInfoBar.Message = string.IsNullOrWhiteSpace(row.Url) ? row.Subtitle : $"{row.Url}\n{row.Subtitle}";
            StatusInfoBar.IsOpen = true;
        };
        flyout.Items.Add(detailsItem);

        flyout.ShowAt(fe, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(fe) });
    }
}
