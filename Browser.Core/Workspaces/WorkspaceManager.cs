using System;
using System.Collections.Generic;
using System.Linq;
using Browser.Core.Tabs;

namespace Browser.Core.Workspaces;

public sealed class WorkspaceManager
{
    private readonly List<SpaceModel> _spaces = [];
    private readonly ITabManager _tabManager;

    public IReadOnlyList<SpaceModel> Spaces => _spaces;
    public SpaceModel ActiveSpace { get; private set; }

    public event Action? SpacesChanged;
    public event Action<SpaceModel>? ActiveSpaceChanged;

    public WorkspaceManager(ITabManager tabManager)
    {
        _tabManager = tabManager;
        var initial = new SpaceModel
        {
            Id = _tabManager.ActiveSpaceId,
            Name = SpaceModel.Defaults[0].Name,
            AccentHex = SpaceModel.Defaults[0].AccentHex,
            IconGlyph = SpaceModel.Defaults[0].Glyph,
            OrderIndex = 0
        };
        _spaces.Add(initial);
        ActiveSpace = initial;
    }

    public void LoadSpaces(IReadOnlyList<SpaceModel> spaces, Guid? activeSpaceId = null)
    {
        _spaces.Clear();
        if (spaces.Count == 0)
        {
            _spaces.Add(new SpaceModel
            {
                Id = _tabManager.ActiveSpaceId,
                Name = "Personal",
                AccentHex = "#5B8AF0",
                IconGlyph = "\uE774",
                OrderIndex = 0
            });
        }
        else
        {
            _spaces.AddRange(spaces.OrderBy(s => s.OrderIndex));
        }

        ActiveSpace = _spaces.FirstOrDefault(s => s.Id == activeSpaceId) ?? _spaces[0];
        SpacesChanged?.Invoke();
    }

    public SpaceModel CreateSpace(string name, string? accentHex = null, string? iconGlyph = null)
    {
        var idx = _spaces.Count;
        var def = SpaceModel.Defaults[idx % SpaceModel.Defaults.Length];
        var space = new SpaceModel
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"Space {idx + 1}" : name.Trim(),
            AccentHex = string.IsNullOrWhiteSpace(accentHex) ? def.AccentHex : accentHex,
            IconGlyph = string.IsNullOrWhiteSpace(iconGlyph) ? def.Glyph : iconGlyph,
            OrderIndex = idx
        };

        _spaces.Add(space);
        SwitchSpace(space.Id);
        SpacesChanged?.Invoke();
        return space;
    }

    public void SwitchSpace(Guid spaceId)
    {
        var target = _spaces.FirstOrDefault(s => s.Id == spaceId);
        if (target is null || target.Id == ActiveSpace.Id)
        {
            return;
        }

        ActiveSpace.ActiveTabId = _tabManager.ActiveTab?.Id;
        ActiveSpace = target;
        _tabManager.SwitchSpace(target.Id, target.ActiveTabId);
        ActiveSpaceChanged?.Invoke(target);
        SpacesChanged?.Invoke();
    }

    public void RenameSpace(Guid spaceId, string newName)
    {
        var target = _spaces.FirstOrDefault(s => s.Id == spaceId);
        if (target is null || string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        target.Name = newName.Trim();
        SpacesChanged?.Invoke();
    }

    public bool DeleteSpace(Guid spaceId)
    {
        if (_spaces.Count <= 1)
        {
            return false;
        }

        var target = _spaces.FirstOrDefault(s => s.Id == spaceId);
        if (target is null)
        {
            return false;
        }

        if (ActiveSpace.Id == spaceId)
        {
            var fallback = _spaces.First(s => s.Id != spaceId);
            SwitchSpace(fallback.Id);
        }

        foreach (var tab in _tabManager.GetTabsForSpace(spaceId).ToList())
        {
            _tabManager.CloseTab(tab.Id);
        }

        _spaces.Remove(target);
        for (int i = 0; i < _spaces.Count; i++)
        {
            _spaces[i].OrderIndex = i;
        }

        SpacesChanged?.Invoke();
        return true;
    }
}
