using Content.Shared._RMC14.Admin;

namespace Content.Shared.Verbs;

public abstract partial class SharedVerbSystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>
    /// Z-levels: a verb whose target lives on a different map/level must never perform a physical action,
    /// even if its handler forgot to check CanAccess.
    /// </summary>
    private bool IsBlockedCrossMapVerb(EntityUid user, EntityUid target, Verb verb)
    {
        return IsCrossMapVerb(user, target) && !IsZLevelSafeVerb(verb);
    }

    /// <summary>
    /// Z-levels: while peeking at another level the player may examine entities there, but every
    /// physical verb (use, activate, pull, pick up, ...) has to be hidden. Most verb handlers already
    /// respect CanAccess, this also catches the ones that do not.
    /// </summary>
    private void RemoveBlockedCrossMapVerbs(EntityUid user, EntityUid target, bool force, SortedSet<Verb> verbs)
    {
        if (!force && IsCrossMapVerb(user, target))
            verbs.RemoveWhere(verb => !IsZLevelSafeVerb(verb));
    }

    /// <summary>
    /// Z-levels: true when <paramref name="user"/> and <paramref name="target"/> are on different maps,
    /// i.e. on different z-levels (vertically stacked maps share world coordinates but never touch).
    /// </summary>
    public bool IsCrossMapVerb(EntityUid user, EntityUid target)
    {
        return _transform.GetMapId(user) != _transform.GetMapId(target);
    }

    /// <summary>
    /// Z-levels: verbs that do not physically interact with the target and may therefore run while the
    /// player is only peeking at the target's level (examine and admin verbs).
    /// </summary>
    public static bool IsZLevelSafeVerb(Verb verb)
    {
        return verb is ExamineVerb || verb is VvVerb || verb is RMCAdminVerb;
    }
}
