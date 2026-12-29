using System;
using System.Collections.Generic;
using System.Linq;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Utilities;
using Browser.Core.Workspaces;
using Microsoft.Extensions.Logging;

namespace Browser.Services;

public sealed record MultiWindowSessionSnapshot(
    IReadOnlyList<SpaceModel> Spaces,
    IReadOnlyList<TabGroupModel> Groups,
    IReadOnlyList<BrowserTabModel> Tabs,
    Guid ActiveSpaceId);

public sealed class SessionPersistenceService : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceStore _workspaceStore;
    private readonly SessionStore _sessionStore;
    private readonly ClosedTabStore _closedTabStore;
    private readonly ITabManager _tabManager;
    private readonly WorkspaceManager _workspaceManager;
    private readonly BrowserSettings _settings;
    private readonly ILogger<SessionPersistenceService> _logger;
    private readonly Func<MultiWindowSessionSnapshot?>? _multiWindowSnapshotProvider;
    private readonly Debouncer _debouncer = new(TimeSpan.FromSeconds(2.5));
    private const string ActiveSpaceKey = "active_space_id";
    private bool _isLoaded;
    private bool _hooked;

    public SessionPersistenceService(
        SettingsStore settingsStore,
        WorkspaceStore workspaceStore,
        SessionStore sessionStore,
        ClosedTabStore closedTabStore,
        ITabManager tabManager,
        WorkspaceManager workspaceManager,
        BrowserSettings settings,
        ILogger<SessionPersistenceService> logger,
        Func<MultiWindowSessionSnapshot?>? multiWindowSnapshotProvider = null)
    {
        _settingsStore = settingsStore;
        _workspaceStore = workspaceStore;
        _sessionStore = sessionStore;
        _closedTabStore = closedTabStore;
        _tabManager = tabManager;
        _workspaceManager = workspaceManager;
        _settings = settings;
        _logger = logger;
        _multiWindowSnapshotProvider = multiWindowSnapshotProvider;
    }

    public void RestoreSession()
    {
        try
        {
            var spaces = _workspaceStore.LoadAll();
            Guid? activeSpaceId = Guid.TryParse(_settingsStore.GetString(ActiveSpaceKey), out var parsedSpace)
                ? parsedSpace
                : null;

            _workspaceManager.LoadSpaces(spaces, activeSpaceId);
            var activeSpace = _workspaceManager.ActiveSpace;

            var recentClosed = _closedTabStore.GetRecent(30);
            if (recentClosed.Count > 0)
            {
                _tabManager.LoadClosedHistory(recentClosed);
            }

            bool shouldRestore = _settings.StartupBehavior == StartupBehavior.RestorePreviousSession && _settings.RestoreLastSession;
            if (shouldRestore)
            {
                var session = _sessionStore.Load();
                if (session.Tabs.Count > 0)
                {
                    _tabManager.ReplaceState(session.Tabs, session.Groups, activeSpace.Id, activeSpace.ActiveTabId);
                    _logger.LogInformation("Restored {TabCount} tabs across {SpaceCount} spaces (all background tabs lazy/unloaded)",
                        session.Tabs.Count, _workspaceManager.Spaces.Count);
                    _isLoaded = true;
                    HookAutoSave();
                    return;
                }
            }

            _tabManager.SwitchSpace(activeSpace.Id, activeSpace.ActiveTabId);
            if (_settings.StartupBehavior == StartupBehavior.OpenHomepage &&
                !string.IsNullOrWhiteSpace(_settings.HomepageUrl) &&
                !_settings.HomepageUrl.Equals("mew://newtab", StringComparison.OrdinalIgnoreCase) &&
                _tabManager.ActiveTab is { } homeTab)
            {
                homeTab.Url = _settings.HomepageUrl.Trim();
                homeTab.Title = homeTab.Url;
            }
            _isLoaded = true;
            HookAutoSave();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed restoring session from SQLite; starting with clean tab");
            _isLoaded = true;
            HookAutoSave();
        }
    }

    public void AttachSecondaryWindow()
    {
        var recentClosed = _closedTabStore.GetRecent(30);
        if (recentClosed.Count > 0)
        {
            _tabManager.LoadClosedHistory(recentClosed);
        }
        _isLoaded = true;
        HookAutoSave();
    }

    public void ScheduleSave()
    {
        if (!_isLoaded) return;
        _debouncer.Schedule(() =>
        {
            SaveNow();
            return System.Threading.Tasks.Task.CompletedTask;
        });
    }

    public void SaveNow()
    {
        try
        {
            _workspaceManager.ActiveSpace.ActiveTabId = _tabManager.ActiveTab?.Id;

            if (_multiWindowSnapshotProvider?.Invoke() is { } combined && combined.Tabs.Count > 0)
            {
                _workspaceStore.SaveAll(combined.Spaces);
                _settingsStore.SetString(ActiveSpaceKey, combined.ActiveSpaceId.ToString());
                _sessionStore.Save(combined.Tabs, combined.Groups);
                return;
            }

            _workspaceStore.SaveAll(_workspaceManager.Spaces);
            _settingsStore.SetString(ActiveSpaceKey, _workspaceManager.ActiveSpace.Id.ToString());
            _sessionStore.Save(_tabManager.Tabs, _tabManager.Groups);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed saving session state");
        }
    }

    private void OnActiveTabChanged(BrowserTabModel? _) => ScheduleSave();

    private void OnTabClosedRecorded(ClosedTabEntry entry)
    {
        try
        {
            _closedTabStore.Push(entry);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed persisting closed tab history");
        }
    }

    private void OnTabRestored(BrowserTabModel _)
    {
        try
        {
            _closedTabStore.PopLatest();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed updating persisted closed tab stack");
        }
    }

    private void HookAutoSave()
    {
        if (_hooked) return;
        _hooked = true;
        _tabManager.TabsChanged += ScheduleSave;
        _tabManager.ActiveTabChanged += OnActiveTabChanged;
        _tabManager.TabClosedRecorded += OnTabClosedRecorded;
        _tabManager.TabRestored += OnTabRestored;
        _workspaceManager.SpacesChanged += ScheduleSave;
    }

    public void Dispose()
    {
        if (_hooked)
        {
            _tabManager.TabsChanged -= ScheduleSave;
            _tabManager.ActiveTabChanged -= OnActiveTabChanged;
            _tabManager.TabClosedRecorded -= OnTabClosedRecorded;
            _tabManager.TabRestored -= OnTabRestored;
            _workspaceManager.SpacesChanged -= ScheduleSave;
            _hooked = false;
        }
        _debouncer.Dispose();
    }
}
