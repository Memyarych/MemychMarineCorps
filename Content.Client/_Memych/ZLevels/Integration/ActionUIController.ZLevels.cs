using System.Collections.Generic;
using System.Linq;
using Content.Client.Actions;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;

namespace Content.Client.UserInterface.Systems.Actions;

public sealed partial class ActionUIController
{
    [Dependency] private IConfigurationManager _cfg = default!;

    private static readonly EntProtoId ZLevelLookUpActionId = "ActionToggleLookUp";
    private static readonly EntProtoId ZLevelLookDownActionId = "ActionToggleLookDown";

    private void InitializeZLevelActionVisibility()
    {
        _cfg.OnValueChanged(CCVars.ZLevelsUiShowLookActions, _ => RefreshZLevelActionVisibility());
    }

    private bool IsZLevelLookAction(EntityUid actionId)
    {
        if (EntityManager.TryGetComponent<MetaDataComponent>(actionId, out var meta) &&
            meta.EntityPrototype is { } proto &&
            (proto.ID == ZLevelLookUpActionId.ToString() || proto.ID == ZLevelLookDownActionId.ToString()))
        {
            return true;
        }

        if (_playerManager.LocalEntity is { } player &&
            EntityManager.TryGetComponent<ZLevelViewerComponent>(player, out var viewer))
        {
            return actionId == viewer.ActionEntity || actionId == viewer.LookDownActionEntity;
        }

        return false;
    }

    private bool IsZLevelLookActionHidden(EntityUid actionId)
    {
        return !_cfg.GetCVar(CCVars.ZLevelsUiShowLookActions) && IsZLevelLookAction(actionId);
    }

    private void RefreshZLevelActionVisibility()
    {
        if (_actionsSystem == null)
            return;

        _actions.RemoveAll(action => action is { } uid && IsZLevelLookActionHidden(uid));

        var existing = new HashSet<EntityUid>();
        foreach (var action in _actions)
        {
            if (action is { } uid)
                existing.Add(uid);
        }

        var missing = _actionsSystem.GetClientActions()
            .Where(action => action.Comp.AutoPopulate &&
                             !existing.Contains(action.Owner) &&
                             !IsZLevelLookActionHidden(action.Owner))
            .ToList();

        if (missing.Count > 0)
        {
            missing.Sort(ActionsSystem.ActionComparer);
            foreach (var action in missing)
                _actions.Add(action.Owner);
        }

        RefreshVehicleHotbarOverride(forceUpdate: true);
        QueueWindowUpdate();
    }
}
