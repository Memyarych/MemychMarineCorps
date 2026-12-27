using System.Numerics;
using Content.Client.Gameplay;
using Content.Client.Viewport;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.Examine;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Client.ContextMenu.UI
{
    public sealed partial class EntityMenuUIController
    {
        private bool RemoveIfHiddenByZLevel(EntityUid player, EntityUid entity)
        {
            if (!_verbSystem.IsHiddenByZLevel(player, entity))
                return false;

            RemoveEntity(entity);
            return true;
        }
    }
}

namespace Content.Client.Gameplay
{
    public partial class GameplayStateBase
    {
        private (MapCoordinates Coordinates, EntityUid? Entity) GetZLevelClickedEntity(
            ScalingViewport svp,
            Vector2 pointerPosition)
        {
            var pointerEye = svp.GetZLevelInteractionEye(pointerPosition);
            var mousePosWorld = svp.PixelToMap(pointerPosition, pointerEye);
            return (mousePosWorld, GetClickedEntity(mousePosWorld, pointerEye));
        }
    }
}

namespace Content.Client.Outline
{
    public sealed partial class InteractionOutlineSystem
    {
        [Dependency] private SharedTransformSystem _transform = default!;
        [Dependency] private SharedZLevelsSystem _zLevels = default!;

        private static EntityUid? GetZLevelHoveredEntity(
            GameplayStateBase screen,
            ScalingViewport svp,
            Vector2 mousePos)
        {
            var pointerEye = svp.GetZLevelInteractionEye(mousePos);
            var mousePosWorld = svp.PixelToMap(mousePos, pointerEye);
            return screen.GetClickedEntity(mousePosWorld, pointerEye);
        }

        private EntityUid? FilterHiddenByZLevelHover(ICommonSession? localSession, EntityUid? entityToClick)
        {
            if (entityToClick is not { } hoveredZLevel ||
                localSession?.AttachedEntity is not { } attached ||
                !TryComp<TransformComponent>(attached, out var playerXform) ||
                !TryComp<TransformComponent>(hoveredZLevel, out var hoveredXform) ||
                playerXform.MapUid is not { } playerMap ||
                hoveredXform.MapUid is not { } hoveredMap ||
                playerMap == hoveredMap ||
                !_zLevels.TryGetZLevelOffset(playerMap, hoveredMap, out var zOffset) ||
                zOffset == 0 ||
                _zLevels.IsPeekingAtLevel(attached, _transform.GetMapCoordinates(hoveredZLevel, hoveredXform)))
            {
                return entityToClick;
            }

            return null;
        }
    }
}

namespace Content.Client.Verbs
{
    public sealed partial class VerbSystem
    {
        [Dependency] private SharedTransformSystem _transform = default!;
        [Dependency] private SharedZLevelsSystem _zLevels = default!;

        /// <summary>
        ///     Z-levels: true if <paramref name="entity"/> is on an adjacent level the player could peek at,
        ///     but the separating floor is solid at its position, so it must not appear in the context menu.
        /// </summary>
        public bool IsHiddenByZLevel(EntityUid player, EntityUid entity)
        {
            // Ghosts, admins and other observers that are allowed to see through occluders keep their
            // usual behavior; only regular players are restricted by the floor between levels.
            if (TryComp<ExaminerComponent>(player, out var examiner) &&
                (examiner.SkipChecks || !examiner.CheckInRangeUnOccluded))
            {
                return false;
            }

            if (!TryComp<TransformComponent>(player, out var playerXform) ||
                !TryComp<TransformComponent>(entity, out var entityXform) ||
                playerXform.MapUid is not { } playerMap ||
                entityXform.MapUid is not { } entityMap ||
                playerMap == entityMap)
            {
                return false;
            }

            // Only filter maps that belong to the same z-level network. Unrelated cameras/overwatch
            // maps must keep behaving as before.
            if (!_zLevels.TryGetZLevelOffset(playerMap, entityMap, out var offset) || offset == 0)
                return false;

            var worldPos = _transform.GetMapCoordinates(entity, entityXform);
            return !_zLevels.IsPeekingAtLevel(player, worldPos);
        }

        private void RemoveHiddenByZLevel(EntityUid player, List<EntityUid> entities)
        {
            for (var i = entities.Count - 1; i >= 0; i--)
            {
                if (IsHiddenByZLevel(player, entities[i]))
                    entities.RemoveSwap(i);
            }
        }
    }
}
