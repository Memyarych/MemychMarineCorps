using Robust.Server.GameStates;
using Robust.Shared.Analyzers;

namespace Content.Server._Memych.ZLevels.Core.PVS;

public sealed partial class PvsOverrideSystem : EntitySystem
{
    [Dependency] private Robust.Server.GameStates.PvsOverrideSystem _pvs = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PvsOverrideComponent, ComponentStartup>(OnPvsStartup);
        SubscribeLocalEvent<PvsOverrideComponent, ComponentShutdown>(OnPvsShutdown);
    }

    private void OnPvsShutdown(Entity<PvsOverrideComponent> ent, ref ComponentShutdown args)
    {
        _pvs.RemoveGlobalOverride(ent);
    }

    private void OnPvsStartup(Entity<PvsOverrideComponent> ent, ref ComponentStartup args)
    {
        _pvs.AddGlobalOverride(ent);
    }

}