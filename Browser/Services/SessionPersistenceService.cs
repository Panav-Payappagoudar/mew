using System;
using System.Linq;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Utilities;
using Browser.Core.Workspaces;
using Microsoft.Extensions.Logging;

namespace Browser.Services;

public sealed class SessionPersistenceService : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceStore _workspaceStore;
    private readonly SessionStore _sessionStore;
    private readonly ITabManager _tabManager;
    private readonly WorkspaceManager _workspaceManager;
    private readonly BrowserSettings _settings;
    private readonly ILogger<SessionPersistenceService> _logger;
    private readonly Debouncer _debouncer = new(TimeSpan.FromSeconds(2.5));
    private const string ActiveSpaceKey = "active_space_id";
    private bool _isLoaded;

    public SessionPersistenceService(
        SettingsStore settingsStore,
        WorkspaceStore workspaceStore,
        SessionStore sessionStore,
        ITabManager tabManager,
        WorkspaceManager workspaceManager,
        BrowserSettings settings,
        ILogger<SessionPersistenceService> logger)
    {
        _settingsStore = settingsStore;
        _workspaceStore = workspaceStore;
        _sessionStore = sessionStore;
        _tabManager = tabManager;
        _workspaceManager = workspaceManager;
        _settings = settings;
        _logger = logger;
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

            if (_settings.RestoreLastSession)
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
            _workspaceStore.SaveAll(_workspaceManager.Spaces);
            _settingsStore.SetString(ActiveSpaceKey, _workspaceManager.ActiveSpace.Id.ToString());
            _sessionStore.Save(_tabManager.Tabs, _tabManager.Groups);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed saving session state");
        }
    }

    private void HookAutoSave()
    {
        _tabManager.TabsChanged += ScheduleSave;
        _tabManager.ActiveTabChanged += _ => ScheduleSave();
        _workspaceManager.SpacesChanged += ScheduleSave;
    }

    public void Dispose()
    {
        _debouncer.Dispose();
    }
}
