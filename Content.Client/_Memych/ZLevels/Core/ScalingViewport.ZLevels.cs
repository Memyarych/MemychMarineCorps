using System.Numerics;
using Content.Client._Memych.ZLevels.Core;
using Content.Client.Gameplay;
using Content.Shared.CCVar;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private ITileDefinitionManager _tile = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    private ClientZLevelsSystem? _zLevels;
    private SharedMapSystem? _mapSystem;

    private EntityQuery<TransformComponent>? _xformQuery;
    private EntityQuery<MapComponent>? _mapQuery;

    private IEye? _fallbackEye;

    /// <summary>
    /// How long a "does this level have any empty tile on screen" result stays valid. The check
    /// scans the whole draw box, so doing it every frame for every level was the dominant client
    /// cost of z-level rendering.
    /// </summary>
    private static readonly TimeSpan EmptyTilesCacheDuration = TimeSpan.FromSeconds(0.2f);

    /// <summary>
    /// Camera movement below this distance (in tiles²) keeps the cached screen-tile scan valid.
    /// </summary>
    private const float CachePositionToleranceSquared = 0.25f;

    private sealed class EmptyTilesCacheEntry
    {
        public Vector2 Position;
        public Vector2i ViewportSize;
        public double Rotation;
        public Vector2 Scale;
        public TimeSpan ExpiresAt;
        public bool Result;
    }

    private readonly Dictionary<EntityUid, EmptyTilesCacheEntry> _emptyTilesCache = new();
    private EntityUid? _lastBaseMap;

    private EntityUid? _visibleAboveCacheMap;
    private Vector2 _visibleAboveCachePosition;
    private TimeSpan _visibleAboveCacheExpiresAt;
    private int _visibleAboveCacheResult;

    /// <summary>
    /// Lowest depth that was rendered on the previous frame. Used to decide whether the level below
    /// is actually visible and can be targeted by the cursor.
    /// </summary>
    private int _lastLowestDepth;

    /// <summary>
    /// We are looking for at least one empty tile on the screen.
    /// This is used to ensure that it makes sense to draw the z-planes and that they are visible.
    /// </summary>
    public bool TryFindEmptyTiles(EntityUid mapUid)
    {
        if (_eye is null && _fallbackEye is null)
            return true;

        EnsureViewportCreated();

        return TryFindEmptyTiles(mapUid, _fallbackEye ?? _eye, _viewport);
    }

    private bool TryFindEmptyTiles(EntityUid mapUid, IEye? eye, IClydeViewport? viewport)
    {
        if (_xformQuery is null || !_xformQuery.Value.TryComp(mapUid, out var xform))
            return true;

        if (eye is null || viewport is null)
            return true;

        var mapId = xform.MapID;
        var viewportSize = viewport.Size;
        if (viewportSize.X <= 0 || viewportSize.Y <= 0)
            return true;

        // Use this viewport's own eye and render size instead of the main viewport's screen
        // coordinates, so secondary viewports (security cameras, dropship/sentry monitors, ...)
        // scan the world area they actually render.
        Vector2 bottomLeft;
        Vector2 bottomRight;
        Vector2 topLeft;
        Vector2 topRight;
        var previousEye = viewport.Eye;
        viewport.Eye = eye;
        try
        {
            bottomLeft = viewport.LocalToWorld(new Vector2(0, viewportSize.Y)).Position;
            bottomRight = viewport.LocalToWorld(new Vector2(viewportSize.X, viewportSize.Y)).Position;
            topLeft = viewport.LocalToWorld(new Vector2(0, 0)).Position;
            topRight = viewport.LocalToWorld(new Vector2(viewportSize.X, 0)).Position;
        }
        finally
        {
            viewport.Eye = previousEye;
        }

        var minX = MathF.Min(MathF.Min(bottomLeft.X, bottomRight.X), MathF.Min(topLeft.X, topRight.X));
        var minY = MathF.Min(MathF.Min(bottomLeft.Y, bottomRight.Y), MathF.Min(topLeft.Y, topRight.Y));
        var maxX = MathF.Max(MathF.Max(bottomLeft.X, bottomRight.X), MathF.Max(topLeft.X, topRight.X));
        var maxY = MathF.Max(MathF.Max(bottomLeft.Y, bottomRight.Y), MathF.Max(topLeft.Y, topRight.Y));

        var mapCoordsBottomLeft = new MapCoordinates(new Vector2(minX, minY), mapId);

        if (_mapSystem is null || !_mapSystem.TryFindGridAt(mapUid, mapCoordsBottomLeft.Position, out var gridUid, out var grid))
            return true;

        var tileBottomLeft = _mapSystem.TileIndicesFor(gridUid, grid, mapCoordsBottomLeft);
        var tileTopRight = _mapSystem.TileIndicesFor(gridUid, grid,
            new MapCoordinates(new Vector2(maxX, maxY), mapId));

        for (var x = tileBottomLeft.X - 1; x <= tileTopRight.X + 1; x++)
        {
            for (var y = tileBottomLeft.Y - 1; y <= tileTopRight.Y + 1; y++)
            {
                var tile = _mapSystem.GetTileRef(gridUid, grid, new Vector2i(x, y));
                var tileDef = (ContentTileDefinition)_tile[tile.Tile.TypeId];
                if (tileDef.Transparent || tile.Tile.IsEmpty)
                    return true;
            }
        }

        return false;
    }

    private bool TryFindEmptyTilesCached(EntityUid mapUid, Vector2 eyePosition, IEye eye, IClydeViewport viewport)
    {
        var now = _gameTiming.CurTime;
        var viewportSize = viewport.Size;
        var rotation = eye.Rotation.Theta;
        var scale = eye.Scale;

        if (_emptyTilesCache.TryGetValue(mapUid, out var entry) &&
            now < entry.ExpiresAt &&
            entry.ViewportSize == viewportSize &&
            entry.Rotation == rotation &&
            entry.Scale == scale &&
            Vector2.DistanceSquared(entry.Position, eyePosition) < CachePositionToleranceSquared)
        {
            return entry.Result;
        }

        var result = TryFindEmptyTiles(mapUid, eye, viewport);
        _emptyTilesCache[mapUid] = new EmptyTilesCacheEntry
        {
            Position = eyePosition,
            ViewportSize = viewportSize,
            Rotation = rotation,
            Scale = scale,
            ExpiresAt = now + EmptyTilesCacheDuration,
            Result = result,
        };

        return result;
    }

    private int GetVisibleZLevelsAboveCached(EntityUid player, EntityUid mapUid, Vector2 eyePosition)
    {
        var now = _gameTiming.CurTime;

        if (_visibleAboveCacheMap == mapUid &&
            now < _visibleAboveCacheExpiresAt &&
            Vector2.DistanceSquared(_visibleAboveCachePosition, eyePosition) < CachePositionToleranceSquared)
        {
            return _visibleAboveCacheResult;
        }

        var result = _zLevels?.GetVisibleZLevelsAbove(player, mapUid) ?? 0;

        _visibleAboveCacheMap = mapUid;
        _visibleAboveCachePosition = eyePosition;
        _visibleAboveCacheExpiresAt = now + EmptyTilesCacheDuration;
        _visibleAboveCacheResult = result;

        return result;
    }

    /// <summary>
    ///     True for the viewport the local player sees the world through (the main viewport).
    ///     Secondary viewports (security cameras, dropship/sentry monitors, ...) have their own
    ///     eyes and must not use the local player's z-level look state.
    /// </summary>
    private bool IsMainViewport()
    {
        return ReferenceEquals(this, _eyeManager.MainViewport) ||
               (_eye is not null && ReferenceEquals(_eye, _eyeManager.CurrentEye));
    }

    /// <summary>
    ///     Z-level offset currently targeted by the cursor for interaction.
    ///     0 = the player's own level, 1 = the level above, -1 = the level below.
    /// </summary>
    public int GetZLevelInteractionOffset()
    {
        if (!IsMainViewport())
            return 0;

        if (_player.LocalEntity is not { } player ||
            !_entityManager.TryGetComponent<ZLevelViewerComponent>(player, out var viewer) ||
            !_entityManager.TryGetComponent<TransformComponent>(player, out var xform) ||
            xform.MapUid is not { } mapUid)
        {
            return 0;
        }

        if (viewer.LookDown && _lastLowestDepth <= -1 &&
            _zLevels is not null && _zLevels.TryMapOffset(mapUid, -1, out _))
        {
            return -1;
        }

        if (viewer.LookUp && _fallbackEye is not null &&
            GetClientMaxZLevelsAboveRendering() > 0 &&
            GetVisibleZLevelsAboveCached(player, mapUid, _fallbackEye.Position.Position) > 0)
        {
            return 1;
        }

        return 0;
    }

    private int GetClientMaxZLevelsBelowRendering()
    {
        var serverMax = Math.Max(0, SharedZLevelsSystem.MaxZLevelsBelowRendering);
        if (serverMax == 0)
            return 0;

        var clientMax = _cfg.GetCVar(CCVars.ZLevelsRenderingClientMaxZLevelsBelowRendering);
        return Math.Clamp(clientMax, 1, serverMax);
    }

    private int GetClientMaxZLevelsAboveRendering()
    {
        var serverMax = Math.Max(0, SharedZLevelsSystem.MaxZLevelsAboveRendering);
        if (serverMax == 0)
            return 0;

        var clientMax = _cfg.GetCVar(CCVars.ZLevelsRenderingClientMaxZLevelsAboveRendering);
        return Math.Clamp(clientMax, 1, serverMax);
    }

    /// <summary>
    ///     An eye placed on the level the cursor is targeting, using the same offset the renderer used
    ///     for that level. Null only if there is no eye to base it on.
    /// </summary>
    /// <param name="cursorPixels">
    ///     When provided, the other level is only focused if the cursor is actually over an opening in the
    ///     floor between the levels. Over a solid tile the player's own level stays targeted, so the cursor
    ///     can never see or click through a solid floor.
    /// </param>
    public IEye? GetZLevelInteractionEye(Vector2? cursorPixels = null)
    {
        var baseEye = _eye ?? _fallbackEye;
        if (baseEye is null)
            return null;

        var offset = GetZLevelInteractionOffset();
        if (offset == 0 || _zLevels is null || _player.LocalEntity is not { } player)
            return baseEye;

        if (!_entityManager.TryGetComponent<TransformComponent>(player, out var xform) ||
            xform.MapUid is not { } mapUid ||
            !_zLevels.TryMapOffset(mapUid, offset, out var targetMap) ||
            !_entityManager.TryGetComponent<MapComponent>(targetMap.Owner, out var mapComp))
        {
            return baseEye;
        }

        var zEye = CreateZLevelEye(baseEye, offset, offset, offset, mapComp.MapId, IsMainViewport());

        if (cursorPixels is { } cursor)
        {
            // The player's own level always keeps interaction priority: if there is something
            // clickable under the cursor there, hovering and the context menu must keep targeting it
            // even while the player is peeking up or down.
            if (HasClickableUnderCursor(cursor, baseEye))
                return baseEye;

            // IsPeekingAtLevel only returns true when the floor between the player and this level is open
            // at the cursor's position, so a solid floor keeps the interaction on the player's own level.
            var cursorWorld = PixelToMap(cursor, zEye);
            if (!_zLevels.IsPeekingAtLevel(player, cursorWorld))
                return baseEye;

            // Only redirect the cursor when there is actually something clickable on the peeked level.
            // Otherwise the cursor would silently stop interacting with the player's own level (empty
            // ground, tiles, movement clicks) just because the level above/below is open.
            if (!HasClickableUnderCursor(cursor, zEye))
                return baseEye;
        }

        return zEye;
    }

    /// <summary>
    ///     True when a clickable entity is rendered under <paramref name="cursorPixels"/> on the
    ///     map of <paramref name="eye"/>.
    /// </summary>
    private bool HasClickableUnderCursor(Vector2 cursorPixels, IEye eye)
    {
        if (_stateManager.CurrentState is not GameplayStateBase gameplay)
            return false;

        var worldPos = PixelToMap(cursorPixels, eye);
        return gameplay.GetClickedEntity(worldPos, eye) != null;
    }

    /// <summary>
    ///     Converts a screen-space pixel to map coordinates using a specific eye. Used to pick
    ///     entities on the z-level the cursor is aimed at instead of the player's own level.
    /// </summary>
    public MapCoordinates PixelToMap(Vector2 coords, IEye? eye)
    {
        if (eye is null)
            return PixelToMap(coords);

        EnsureViewportCreated();

        Matrix3x2.Invert(GetLocalToScreenMatrix(), out var matrix);
        coords = Vector2.Transform(coords, matrix);

        var previousEye = _viewport!.Eye;
        _viewport.Eye = eye;

        try
        {
            return _viewport.LocalToWorld(coords);
        }
        finally
        {
            _viewport.Eye = previousEye;
        }
    }

    /// <summary>
    ///     Builds the eye used to render or target a z-level at <paramref name="depth"/>, applying the
    ///     same vertical screen offset the stacked levels use.
    /// </summary>
    private static ZEye CreateZLevelEye(
        IEye baseEye,
        int lowestDepth,
        int depth,
        int highestDepth,
        MapId mapId,
        bool mainViewport = false)
    {
        Angle rotation = baseEye.Rotation * -1;
        var offset = rotation.ToWorldVec() * ClientZLevelsSystem.ZLevelOffset * depth;

        return new ZEye(lowestDepth, depth, highestDepth)
        {
            Position = new MapCoordinates(baseEye.Position.Position, mapId),
            DrawFov = baseEye.DrawFov && depth >= 0,
            DrawLight = baseEye.DrawLight,
            Offset = baseEye.Offset + offset,
            Rotation = baseEye.Rotation,
            Scale = baseEye.Scale,
            MainViewport = mainViewport,
        };
    }

    /// <summary>
    ///     A rendered z-level pass: the eye to render with and the depth it represents.
    /// </summary>
    private readonly record struct ZLevelRenderPass(int Depth, IEye Eye);

    private readonly List<ZLevelRenderPass> _renderPasses = new();

    private void RenderSinglePass(IClydeViewport viewport, IEye eye)
    {
        try
        {
            viewport.Eye = eye;
            viewport.ClearColor = Color.Black;
            viewport.AdditionalPass = false;
            viewport.IsFirstPass = true;
            viewport.IsFinalPass = true;
            viewport.Render();
        }
        finally
        {
            viewport.AdditionalPass = false;
            viewport.IsFirstPass = true;
            viewport.IsFinalPass = true;
            viewport.ClearColor = Color.Black;
            viewport.Eye = eye;
        }
    }

    private void RenderZLevels(IClydeViewport viewport)
    {
        if (_eye is null)
            return;

        _fallbackEye = _eye;

        _xformQuery ??= _entityManager.GetEntityQuery<TransformComponent>();
        _mapQuery ??= _entityManager.GetEntityQuery<MapComponent>();

        _zLevels ??= _entityManager.System<ClientZLevelsSystem>();
        _mapSystem ??= _entityManager.System<SharedMapSystem>();

        var baseEye = _fallbackEye;
        var isMainViewport = IsMainViewport();

        EntityUid baseMapUid;
        if (_mapSystem is null ||
            !_mapSystem.TryGetMap(baseEye.Position.MapId, out var baseMapEntity) ||
            baseMapEntity is not { } mapUid ||
            !_entityManager.HasComponent<ZLevelMapComponent>(mapUid))
        {
            // Not a z-level map (or the viewport eye is not on a map yet): render normally.
            RenderSinglePass(viewport, baseEye);
            return;
        }

        baseMapUid = mapUid;

        // Cached tile scans are only meaningful within one map. Entering another map invalidates them.
        if (_lastBaseMap != baseMapUid)
        {
            _lastBaseMap = baseMapUid;
            _emptyTilesCache.Clear();
            _visibleAboveCacheMap = null;
            _lastLowestDepth = 0;
        }

        var eyePosition = baseEye.Position.Position;

        // Only the local player's main viewport uses the player's look state (and therefore renders
        // upper levels). Camera/monitor viewports render the stack at their own eye/map: their level
        // and the levels below it, independent of what the player is doing.
        var lookUp = 0;
        if (isMainViewport &&
            _player.LocalEntity is { } localPlayer &&
            _entityManager.TryGetComponent<ZLevelViewerComponent>(localPlayer, out var zLevelViewer) &&
            _xformQuery.Value.TryComp(localPlayer, out var playerXform) &&
            playerXform.MapUid == baseMapUid &&
            zLevelViewer.LookUp)
        {
            lookUp = Math.Min(
                GetVisibleZLevelsAboveCached(localPlayer, baseMapUid, eyePosition),
                GetClientMaxZLevelsAboveRendering());
        }

        var lowestDepth = 0;
        var maxBelow = GetClientMaxZLevelsBelowRendering();
        for (var i = 0; i >= -maxBelow; i--)
        {
            var checkingMap = baseMapUid;

            if (i != 0)
            {
                if (!_zLevels.TryMapOffset(baseMapUid, i, out var mapUidBelow))
                    continue;

                checkingMap = mapUidBelow.Owner;
            }

            lowestDepth = i;

            if (!TryFindEmptyTilesCached(checkingMap, eyePosition, baseEye, viewport))
                break;
        }

        _lastLowestDepth = lowestDepth;

        // Resolve every pass up front so IsFinalPass is always set on the last pass that actually
        // renders, even if a requested depth has no map.
        _renderPasses.Clear();
        for (var depth = lowestDepth; depth <= lookUp; depth++)
        {
            IEye eye;
            if (depth == 0)
                eye = baseEye;
            else
            {
                if (!_zLevels.TryMapOffset(baseMapUid, depth, out var passMapUid) ||
                    !_mapQuery.Value.TryComp(passMapUid.Owner, out var mapComp))
                {
                    continue;
                }

                eye = CreateZLevelEye(baseEye, lowestDepth, depth, lookUp, mapComp.MapId, isMainViewport);
            }

            _renderPasses.Add(new ZLevelRenderPass(depth, eye));
        }

        try
        {
            for (var i = 0; i < _renderPasses.Count; i++)
            {
                var pass = _renderPasses[i];
                viewport.Eye = pass.Eye;
                viewport.ClearColor = i == 0 ? Color.Black : null;
                // Only the eye's own level gets the regular world overlays (placement preview,
                // targeting, ...). Overlays that actually belong to each map opt in via
                // DrawOnAdditionalPasses.
                viewport.AdditionalPass = pass.Depth != 0;
                // Fullscreen view effects (such as the weather vision blocker) draw once in the final
                // pass so they cover every stacked level instead of being overdrawn by levels
                // rendered after them.
                viewport.IsFirstPass = i == 0;
                viewport.IsFinalPass = i == _renderPasses.Count - 1;
                viewport.Render();
            }
        }
        finally
        {
            viewport.AdditionalPass = false;
            viewport.IsFirstPass = true;
            viewport.IsFinalPass = true;
            viewport.ClearColor = Color.Black;
            Eye = _fallbackEye;
            viewport.Eye = Eye;
        }
    }

    public sealed partial class ZEye(int lowest, int depth, int high) : Robust.Shared.Graphics.Eye
    {
        public int LowestDepth = lowest;
        public int Depth = depth;
        public int HighestDepth = high;

        /// <summary>
        /// True when this pass belongs to the local player's main viewport rather than to a
        /// secondary/camera viewport.
        /// </summary>
        public bool MainViewport;
    }
}
