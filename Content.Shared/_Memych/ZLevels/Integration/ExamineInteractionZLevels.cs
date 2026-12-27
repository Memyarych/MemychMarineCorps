using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared.Map;

namespace Content.Shared.Examine
{
    public abstract partial class ExamineSystemShared
    {
        [Dependency] private SharedZLevelsSystem _zLevels = default!;

        // Z-levels: allow examine/context-menu targeting of the level the viewer is peeking at.
        private bool IsZLevelPeek(EntityUid examiner, MapCoordinates target)
        {
            // Also require the separating floor to be open at the target's position, otherwise the
            // examine/context menu would let the player see and target entities through a solid floor.
            return _zLevels.IsPeekingAtLevel(examiner, target);
        }

        /// <summary>
        /// Range/occlusion check used for a level the examiner is peeking at. Z-level maps share the
        /// same world coordinates, so the examiner is projected onto the target's map and the normal
        /// raycast runs there instead of requiring the same map id.
        /// </summary>
        private bool InRangeZLevel(EntityUid examiner, EntityUid target)
        {
            return InRangeZLevel(examiner, _transform.GetMapCoordinates(target), GetExaminerRange(examiner));
        }

        private bool InRangeZLevel(EntityUid examiner, MapCoordinates target)
        {
            return InRangeZLevel(examiner, target, GetExaminerRange(examiner));
        }

        private bool InRangeZLevel(EntityUid examiner, MapCoordinates target, float range)
        {
            var origin = new MapCoordinates(_transform.GetWorldPosition(examiner), target.MapId);
            return InRangeUnOccluded(origin, target, range, predicate: null);
        }
    }
}

namespace Content.Shared.Interaction
{
    public abstract partial class SharedInteractionSystem
    {
        /// <summary>
        /// Z-levels: vertically stacked maps share world coordinates, so the physics distance check
        /// reports entities directly above/below each other as overlapping. Entities on different maps
        /// can never physically reach each other, so reject them.
        /// </summary>
        private bool IsSameMap(Entity<TransformComponent?> origin, Entity<TransformComponent?> other)
        {
            return _transform.GetMapId(origin) == _transform.GetMapId(other);
        }

        /// <summary>
        /// Z-levels: variant for callers that pass explicit (e.g. lag-compensated) coordinates for
        /// entities on different maps.
        /// </summary>
        private bool IsUnreachableCrossMap(Entity<TransformComponent?> origin, EntityCoordinates otherCoordinates)
        {
            if (!Resolve(origin, ref origin.Comp, false))
                return false;

            return _transform.GetMapId(otherCoordinates) != origin.Comp.MapID;
        }
    }
}
