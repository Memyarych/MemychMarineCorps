using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.ActionBlocker;
using Content.Shared.Chasm;
using Robust.Shared.Analyzers;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._Memych.ZLevels.Chasm;

public sealed partial class ZLevelChasmSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;

    private static readonly SoundPathSpecifier FallingSound = new("/Audio/Effects/falling.ogg");

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZLevelChasmComponent, ZLevelFallOutOfBoundsEvent>(OnFallOutOfBounds);
    }

    private void OnFallOutOfBounds(Entity<ZLevelChasmComponent> ent, ref ZLevelFallOutOfBoundsEvent args)
    {
        var player = args.Player;

        if (HasComp<ChasmFallingComponent>(player))
            return;

        var attempt = new ZLevelChasmAttempt(player);
        RaiseLocalEvent(player, attempt);

        if (attempt.Cancelled)
            return;

        _audio.PlayPredicted(FallingSound, Transform(player).Coordinates, player);
        var falling = AddComp<ChasmFallingComponent>(player);
        falling.NextDeletionTime = _timing.CurTime + falling.DeletionTime;
        _blocker.UpdateCanMove(player);
    }
}