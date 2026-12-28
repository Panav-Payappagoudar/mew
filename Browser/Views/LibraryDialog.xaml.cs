using System;
using System.Collections.Generic;
using Browser.Core.Storage;
using Browser.Downloads;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.Views;

public sealed partial class LibraryDialog : ContentDialog
{
    public sealed class LibraryItemRow
    {
        public string Section { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Subtitle { get; init; } = string.Empty;
        public string? Url { get; init; }
        public Guid? BookmarkId { get; init; }
        public long? HistoryId { get; init; }
        public DownloadItemViewModel? Download { get; init; }
        public Visibility CanDelete => Download is null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility HasFolderAction => Download is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly BookmarkStore _bookmarks;
    private readonly HistoryStore _history;
    private readonly DownloadManagerService _downloads;
    private readonly Action<string> _openUrlCallback;
    private string _activeSection;

    public LibraryDialog(
        BookmarkStore bookmarks,
        HistoryStore history,
        DownloadManagerService downloads,
        Action<string> openUrlCallback,
        string initialSection = "bookmarks")
    {
        _bookmarks = bookmarks;
        _history = history;
        _downloads = downloads;
        _openUrlCallback = openUrlCallback;
        _activeSection = initialSection;

        InitializeComponent();
        RefreshSectionUI();
    }

    private void RefreshSectionUI()
    {
        BookmarksTabBtn.IsChecked = _activeSection == "bookmarks";
        HistoryTabBtn.IsChecked = _activeSection == "history";
        DownloadsTabBtn.IsChecked = _activeSection == "downloads";
        SearchBox.Visibility = _activeSection == "downloads" ? Visibility.Collapsed : Visibility.Visible;
        ClearSectionBtn.Visibility = _activeSection == "bookmarks" ? Visibility.Collapsed : Visibility.Visible;

        var rows = new List<LibraryItemRow>();
        var q = SearchBox.Text;

        if (_activeSection == "bookmarks")
        {
            foreach (var b in _bookmarks.GetAll(q))
            {
                rows.Add(new LibraryItemRow
                {
                    Section = "bookmarks",
                    Title = b.Title,
                    Subtitle = b.Url,
                    Url = b.Url,
                    BookmarkId = b.Id
                });
            }
        }
        else if (_activeSection == "history")
        {
            foreach (var h in _history.Search(q, 150))
            {
                rows.Add(new LibraryItemRow
                {
                    Section = "history",
                    Title = h.Title,
                    Subtitle = $"{h.Url} · {h.VisitCount} visit{(h.VisitCount == 1 ? "" : "s")}",
                    Url = h.Url,
                    HistoryId = h.Id
                });
            }
        }
        else
        {
            foreach (var d in _downloads.Downloads)
            {
                rows.Add(new LibraryItemRow
                {
                    Section = "downloads",
                    Title = d.FileName,
                    Subtitle = d.StatusText,
                    Download = d
                });
            }
        }

        ItemsList.ItemsSource = rows;
        if (rows.Count == 0)
        {
            EmptyStateText.Text = _activeSection switch
            {
                "bookmarks" => string.IsNullOrWhiteSpace(q) ? "No bookmarks saved yet." : "No bookmarks match your filter.",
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
            RefreshSectionUI();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshSectionUI();

    private void ItemsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryItemRow row) return;
        if (row.Download is { } dl)
        {
            if (dl.IsCompleted) DownloadManagerService.OpenDownloadedFile(dl);
            return;
        }

        if (!string.IsNullOrWhiteSpace(row.Url))
        {
            Hide();
            _openUrlCallback(row.Url);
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
        if (row.BookmarkId is { } bid) _bookmarks.RemoveById(bid);
        if (row.HistoryId is { } hid) _history.DeleteEntry(hid);
        RefreshSectionUI();
    }

    private void ClearSectionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSection == "history") _history.ClearAll();
        else if (_activeSection == "downloads") _downloads.ClearHistory();
        RefreshSectionUI();
    }
}
