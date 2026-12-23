using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared.Analyzers;

namespace Content.Shared._Memych.ZLevels.Ghost;

public abstract partial class SharedZLevelGhostMoverSystem : EntitySystem
{
    [Dependency] private SharedZLevelsSystem _zLevel = null!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZLevelGhostMoverComponent, ZLevelActionDown>(OnZLevelDown);
        SubscribeLocalEvent<ZLevelGhostMoverComponent, ZLevelActionUp>(OnZLevelUp);
    }

    private void OnZLevelDown(Entity<ZLevelGhostMoverComponent> ent, ref ZLevelActionDown args)
    {
        if (args.Handled)
            return;

        args.Handled = _zLevel.TryMoveDown(ent);
    }

    private void OnZLevelUp(Entity<ZLevelGhostMoverComponent> ent, ref ZLevelActionUp args)
    {
        if (args.Handled)
            return;

        args.Handled = _zLevel.TryMoveUp(ent);
    }
}