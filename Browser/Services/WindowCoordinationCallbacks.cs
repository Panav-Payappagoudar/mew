using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Browser.Core.Navigation;

namespace Browser.Services;

public sealed record WindowTargetInfo(Guid WindowId, string DisplayTitle, bool IsPrivate);

public sealed record WindowCoordinationCallbacks(
    Func<Guid, bool, IReadOnlyList<WindowTargetInfo>> GetTransferTargets,
    Func<Guid, Guid, Guid?, Task> MoveTabToWindowAsync,
    Func<Guid, bool, string, IReadOnlyList<OmniboxSuggestion>> SearchOtherWindowTabs,
    Action<Guid, Guid> FocusTabInWindow,
    Action? BroadcastSettingsChanged = null,
    Func<string, string?>? BackupDatabaseBeforeUpdate = null,
    Action? RequestGracefulShutdownForUpdate = null);
