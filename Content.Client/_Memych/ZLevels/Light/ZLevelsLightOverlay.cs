using System.Numerics;
using Content.Client.Light;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.CCVar;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._Memych.ZLevels.Light;

/// <summary>
/// Lets lights bleed between stacked z-levels through openings in the floors that separate them.
/// </summary>
/// <remarks>
/// Purely a rendering trick. Every z-level shares the same map coordinates, so a tile is only lit by a
/// light from another level when every floor between that light and the rendered level is open there.
/// For every rendered z-level pass we therefore look at the lights of up to
/// <see cref="CCVars.ZLevelsLightMaxLevels"/> levels above and below it, attenuate their contribution
/// and draw it additively into that pass's lighting buffer:
/// <list type="bullet">
/// <item>Light from above falls through the openings in the ceilings and lights the floor below them.</item>
/// <item>Light from below rises through the openings in this level's floor and spills onto the floor
/// around them, which is what makes a lamp in the room below visible from the room above.</item>
/// </list>
/// Because the pass only ever draws on its own tiles, the light never recurses: it does not travel
/// along the floors of the other levels, it only crosses the openings.
/// </remarks>
public sealed partial class ZLevelsLightOverlay : Overlay
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;

    private readonly SharedZLevelsSystem _zLevels;
    private readonly LightTreeSystem _lightTree;
    private readonly SharedMapSystem _map;
    private readonly SharedTransformSystem _xform;

    private readonly EntityQuery<ZLevelMapComponent> _zMapQuery;
    private readonly EntityQuery<MapComponent> _mapQuery;
    private readonly EntityQuery<OccluderComponent> _occluderQuery;

    private static readonly ProtoId<ShaderPrototype> AdditiveShader = "ZLevelLightAdditive";

    private readonly ShaderInstance _additive;

    /// <summary>
    /// Minimum contribution that can affect the 8-bit lighting buffer.
    /// </summary>
    private const float MinContribution = 1f / 255f;

    /// <summary>
    /// Accumulated light per world tile shared across grids and z-levels.
    /// </summary>
    private readonly Dictionary<Vector2i, Vector3> _accumulator = new();

    /// <summary>
    /// Caches occluder checks for the light source's level to avoid repeated line of sight walks.
    /// </summary>
    private readonly Dictionary<Vector2i, bool> _occluderCache = new();

    /// <summary>
    /// Caches occluder checks for the rendered level, used when light from below spills over its floor.
    /// </summary>
    private readonly Dictionary<Vector2i, bool> _spillOccluderCache = new();

    /// <summary>
    /// Grids of every floor a light has to cross, cached per map for the current frame.
    /// </summary>
    private readonly Dictionary<MapId, List<Entity<MapGridComponent>>> _planeGrids = new();

    private readonly List<Entity<SharedPointLightComponent, TransformComponent>> _lights = new();
    private List<Entity<MapGridComponent>> _sourceGrids = new();

    /// <summary>
    /// Maps whose floors a light has to cross to reach the current pass, nearest first.
    /// </summary>
    private readonly List<MapId> _planes = new();

    /// <summary>
    /// Open columns a light from below rises through, with its intensity at them.
    /// </summary>
    private readonly List<(Vector2i Tile, float Value)> _portals = new();

    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    // Drawn in every stacked z-level pass, so lights also bleed into the levels below the player.
    public override bool DrawOnAdditionalPasses => true;

    public ZLevelsLightOverlay(IEntityManager entity)
    {
        IoCManager.InjectDependencies(this);

        _zLevels = entity.System<SharedZLevelsSystem>();
        _lightTree = entity.System<LightTreeSystem>();
        _map = entity.System<SharedMapSystem>();
        _xform = entity.System<SharedTransformSystem>();

        _zMapQuery = entity.GetEntityQuery<ZLevelMapComponent>();
        _mapQuery = entity.GetEntityQuery<MapComponent>();
        _occluderQuery = entity.GetEntityQuery<OccluderComponent>();

        _additive = _proto.Index(AdditiveShader).Instance();

        ZIndex = TileEmissionOverlay.ContentZIndex; // Runs alongside TileEmissionOverlay before LightBlurOverlay.
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace || args.Viewport.Eye is not { DrawLight: true })
            return false;

        if (!_cfg.GetCVar(CCVars.ZLevelsLightEnabled))
            return false;

        return _zMapQuery.HasComp(args.MapUid) && _mapQuery.HasComp(args.MapUid);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye is not { } eye)
            return;

        if (!_zMapQuery.TryComp(args.MapUid, out var zMap))
            return;

        var viewport = args.Viewport;
        var before = _overlay.GetOverlay<BeforeLightTargetOverlay>();
        var target = before.EnlargedLightTarget;

        if (target == null)
            return;

        var viewAabb = before.EnlargedBounds.CalcBoundingBox();

        _accumulator.Clear();
        _planeGrids.Clear();

        var maxLevels = Math.Max(0, _cfg.GetCVar(CCVars.ZLevelsLightMaxLevels));
        var perLevel = Math.Clamp(_cfg.GetCVar(CCVars.ZLevelsLightTransmission), 0f, 1f);
        var maxLights = Math.Max(0, _cfg.GetCVar(CCVars.ZLevelsLightMaxLights));
        var occlusion = _cfg.GetCVar(CCVars.ZLevelsLightOcclusion);
        var spillRadius = MathF.Max(0f, _cfg.GetCVar(CCVars.ZLevelsLightSpillRadius));

        // Light on the levels above falls through the openings in their floors and lights the
        // floor of this pass under them.
        var current = new Entity<ZLevelMapComponent?>(args.MapUid, zMap);
        var transmission = 1f;
        _planes.Clear();

        for (var level = 1; level <= maxLevels; level++)
        {
            transmission *= perLevel;
            if (transmission < MinContribution)
                break;

            if (!_zLevels.TryMapOffset(current, 1, out var above, out var aboveMap))
                break;

            // The floor that separates the light source from the level below it.
            _planes.Add(aboveMap.MapId);

            AccumulateAbove(aboveMap.MapId, viewAabb, transmission, maxLights, occlusion);
            current = above.AsNullable();
        }

        // Light on the levels below rises through the openings in this level's floor and spills onto
        // the floor around them, so a lamp in the room below is visible from this level.
        current = new Entity<ZLevelMapComponent?>(args.MapUid, zMap);
        var currentMapId = args.MapId;
        transmission = 1f;
        _planes.Clear();

        for (var level = 1; level <= maxLevels; level++)
        {
            transmission *= perLevel;
            if (transmission < MinContribution)
                break;

            if (!_zLevels.TryMapOffset(current, -1, out var below, out var belowMap))
                break;

            // The floor of the level we are looking from is the first ceiling the light meets.
            _planes.Add(currentMapId);

            AccumulateBelow(belowMap.MapId, viewAabb, transmission, maxLights, occlusion, spillRadius);
            current = below.AsNullable();
            currentMapId = belowMap.MapId;
        }

        if (_accumulator.Count == 0)
            return;

        // Same light target scaling dance as the upstream light overlays.
        var lightScale = viewport.LightRenderTarget.Size / (Vector2) viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);
        var worldHandle = args.WorldHandle;

        worldHandle.RenderInRenderTarget(target,
            () =>
            {
                worldHandle.SetTransform(target.GetWorldToLocalMatrix(eye, scale));
                worldHandle.UseShader(_additive);

                foreach (var (tile, value) in _accumulator)
                {
                    var color = new Color(
                        Math.Clamp(value.X, 0f, 1f),
                        Math.Clamp(value.Y, 0f, 1f),
                        Math.Clamp(value.Z, 0f, 1f));

                    worldHandle.DrawRect(new Box2(tile.X, tile.Y, tile.X + 1, tile.Y + 1), color);
                }

                worldHandle.UseShader(null);
            },
            null);

        worldHandle.SetTransform(Matrix3x2.Identity);
    }

    /// <summary>
    /// Accumulates the lights of a level above the rendered one. The light only reaches this level where
    /// every floor between it and the pass (<see cref="_planes"/>) is open.
    /// </summary>
    private void AccumulateAbove(MapId sourceMapId, Box2 viewAabb, float transmission, int maxLights, bool occlusion)
    {
        _lights.Clear();
        _lightTree.QueryAabb(_lights, sourceMapId, viewAabb);

        if (_lights.Count == 0)
            return;

        _occluderCache.Clear();

        var used = 0;

        foreach (var (_, light, xform) in _lights)
        {
            if (used >= maxLights)
                break;

            if (!light.Enabled || light.ContainerOccluded || light.Radius <= 0f || light.Energy <= 0f)
                continue;

            var (worldPos, worldRot) = _xform.GetWorldPositionRotation(xform);
            var lightPos = worldPos + worldRot.RotateVec(light.Offset);
            var radius = light.Radius;

            var minX = MathF.Max(lightPos.X - radius, viewAabb.Left);
            var maxX = MathF.Min(lightPos.X + radius, viewAabb.Right);
            var minY = MathF.Max(lightPos.Y - radius, viewAabb.Bottom);
            var maxY = MathF.Min(lightPos.Y + radius, viewAabb.Top);

            if (minX > maxX || minY > maxY)
                continue;

            used++;

            _sourceGrids.Clear();
            _map.FindGridsIntersecting(
                sourceMapId,
                new Box2(lightPos.X - radius, lightPos.Y - radius, lightPos.X + radius, lightPos.Y + radius),
                ref _sourceGrids,
                approx: true,
                includeMap: true);

            var lightTile = new Vector2i((int) MathF.Floor(lightPos.X), (int) MathF.Floor(lightPos.Y));
            var radiusSquared = radius * radius;
            var color = light.Color;

            var tileMinX = (int) MathF.Floor(minX);
            var tileMaxX = (int) MathF.Floor(maxX);
            var tileMinY = (int) MathF.Floor(minY);
            var tileMaxY = (int) MathF.Floor(maxY);

            for (var x = tileMinX; x <= tileMaxX; x++)
            {
                for (var y = tileMinY; y <= tileMaxY; y++)
                {
                    var center = new Vector2(x + 0.5f, y + 0.5f);
                    var distanceSquared = Vector2.DistanceSquared(lightPos, center);
                    if (distanceSquared > radiusSquared)
                        continue;

                    var value = Attenuate(
                        MathF.Sqrt(distanceSquared),
                        radius,
                        light.Energy,
                        light.Falloff,
                        light.CurveFactor) * transmission;

                    if (value < MinContribution)
                        continue;

                    var tile = new Vector2i(x, y);

                    if (!ArePlanesOpen(tile, viewAabb))
                        continue;

                    if (occlusion && !HasLineOfSight(_sourceGrids, _occluderCache, lightTile, tile))
                        continue;

                    Add(tile, color, value);
                }
            }
        }
    }

    /// <summary>
    /// Accumulates the lights of a level below the rendered one. Such light enters through the openings
    /// in this level's floor, so it is spread over the floor tiles around those openings instead of
    /// being drawn on the (empty) openings themselves.
    /// </summary>
    private void AccumulateBelow(
        MapId sourceMapId,
        Box2 viewAabb,
        float transmission,
        int maxLights,
        bool occlusion,
        float spillRadius)
    {
        _lights.Clear();
        _lightTree.QueryAabb(_lights, sourceMapId, viewAabb);

        if (_lights.Count == 0)
            return;

        _occluderCache.Clear();
        _spillOccluderCache.Clear();

        // Grids of the pass itself: the surface the rising light spills onto.
        if (!_planeGrids.TryGetValue(_planes[0], out var passGrids))
        {
            passGrids = new List<Entity<MapGridComponent>>();
            _map.FindGridsIntersecting(_planes[0], viewAabb, ref passGrids, approx: true, includeMap: true);
            _planeGrids[_planes[0]] = passGrids;
        }

        var used = 0;

        foreach (var (_, light, xform) in _lights)
        {
            if (used >= maxLights)
                break;

            if (!light.Enabled || light.ContainerOccluded || light.Radius <= 0f || light.Energy <= 0f)
                continue;

            var (worldPos, worldRot) = _xform.GetWorldPositionRotation(xform);
            var lightPos = worldPos + worldRot.RotateVec(light.Offset);
            var radius = light.Radius;

            var minX = MathF.Max(lightPos.X - radius, viewAabb.Left);
            var maxX = MathF.Min(lightPos.X + radius, viewAabb.Right);
            var minY = MathF.Max(lightPos.Y - radius, viewAabb.Bottom);
            var maxY = MathF.Min(lightPos.Y + radius, viewAabb.Top);

            if (minX > maxX || minY > maxY)
                continue;

            used++;

            _sourceGrids.Clear();
            _map.FindGridsIntersecting(
                sourceMapId,
                new Box2(lightPos.X - radius, lightPos.Y - radius, lightPos.X + radius, lightPos.Y + radius),
                ref _sourceGrids,
                approx: true,
                includeMap: true);

            var lightTile = new Vector2i((int) MathF.Floor(lightPos.X), (int) MathF.Floor(lightPos.Y));
            var radiusSquared = radius * radius;
            var color = light.Color;

            var tileMinX = (int) MathF.Floor(minX);
            var tileMaxX = (int) MathF.Floor(maxX);
            var tileMinY = (int) MathF.Floor(minY);
            var tileMaxY = (int) MathF.Floor(maxY);

            _portals.Clear();

            for (var x = tileMinX; x <= tileMaxX; x++)
            {
                for (var y = tileMinY; y <= tileMaxY; y++)
                {
                    var center = new Vector2(x + 0.5f, y + 0.5f);
                    var distanceSquared = Vector2.DistanceSquared(lightPos, center);
                    if (distanceSquared > radiusSquared)
                        continue;

                    var value = Attenuate(
                        MathF.Sqrt(distanceSquared),
                        radius,
                        light.Energy,
                        light.Falloff,
                        light.CurveFactor) * transmission;

                    if (value < MinContribution)
                        continue;

                    var tile = new Vector2i(x, y);

                    // The light can only reach this level through an open column.
                    if (!ArePlanesOpen(tile, viewAabb))
                        continue;

                    if (occlusion && !HasLineOfSight(_sourceGrids, _occluderCache, lightTile, tile))
                        continue;

                    _portals.Add((tile, value));
                }
            }

            foreach (var (portal, value) in _portals)
            {
                SpillFromPortal(passGrids, portal, color, value, spillRadius, occlusion);
            }
        }
    }

    /// <summary>
    /// Spreads the light that rose through <paramref name="portal"/> over the solid floor tiles around it.
    /// </summary>
    private void SpillFromPortal(
        List<Entity<MapGridComponent>> passGrids,
        Vector2i portal,
        Color color,
        float value,
        float spillRadius,
        bool occlusion)
    {
        if (spillRadius <= 0f)
            return;

        var portalCenter = new Vector2(portal.X + 0.5f, portal.Y + 0.5f);
        var radiusSquared = spillRadius * spillRadius;

        var tileMinX = (int) MathF.Floor(portalCenter.X - spillRadius);
        var tileMaxX = (int) MathF.Floor(portalCenter.X + spillRadius);
        var tileMinY = (int) MathF.Floor(portalCenter.Y - spillRadius);
        var tileMaxY = (int) MathF.Floor(portalCenter.Y + spillRadius);

        for (var x = tileMinX; x <= tileMaxX; x++)
        {
            for (var y = tileMinY; y <= tileMaxY; y++)
            {
                var tile = new Vector2i(x, y);
                if (tile == portal)
                    continue;

                var center = new Vector2(x + 0.5f, y + 0.5f);
                var distanceSquared = Vector2.DistanceSquared(portalCenter, center);
                if (distanceSquared > radiusSquared)
                    continue;

                // Only solid tiles of this pass can show the light; open tiles have no surface here.
                if (IsTileOpen(passGrids, center) != false)
                    continue;

                if (occlusion && !HasLineOfSight(passGrids, _spillOccluderCache, portal, tile))
                    continue;

                var distance = MathF.Sqrt(distanceSquared);
                var falloff = Math.Clamp(1f - distance / spillRadius, 0f, 1f);

                Add(tile, color, value * falloff);
            }
        }
    }

    private void Add(Vector2i tile, Color color, float value)
    {
        _accumulator.TryGetValue(tile, out var accumulated);
        _accumulator[tile] = accumulated + new Vector3(color.R, color.G, color.B) * value;
    }

    /// <summary>
    /// Engine point light attenuation matching the original light level.
    /// </summary>
    private static float Attenuate(float distance, float radius, float energy, float falloff, float curveFactor)
    {
        // LIGHTING_HEIGHT in the shader.
        var squaredDistance = distance * distance + 1f;

        var s = Math.Clamp(MathF.Sqrt(squaredDistance) / radius, 0f, 1f);
        var s2 = s * s;
        var curve = MathHelper.Lerp(s, s2, Math.Clamp(curveFactor, 0f, 1f));
        var value = Math.Clamp((1f - s2) * (1f - s2) / (1f + falloff * curve), 0f, 1f);

        return value * energy;
    }

    /// <summary>
    /// True when every floor between the light and this pass is open at <paramref name="tile"/>, i.e. the
    /// light can actually cross them there.
    /// </summary>
    private bool ArePlanesOpen(Vector2i tile, Box2 viewAabb)
    {
        var worldPos = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);

        foreach (var plane in _planes)
        {
            if (!_planeGrids.TryGetValue(plane, out var grids))
            {
                grids = new List<Entity<MapGridComponent>>();
                _map.FindGridsIntersecting(plane, viewAabb, ref grids, approx: true, includeMap: true);
                _planeGrids[plane] = grids;
            }

            if (IsTileOpen(grids, worldPos) == false)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether the tile at <paramref name="worldPos"/> is open (empty or transparent) on all grids that
    /// cover it. Returns null when no grid can resolve the tile, e.g. because it lies outside of them or
    /// its chunk has not been loaded on this client yet.
    /// </summary>
    private bool? IsTileOpen(List<Entity<MapGridComponent>> grids, Vector2 worldPos)
    {
        bool? open = null;

        foreach (var grid in grids)
        {
            if (!_map.TryGetTileRef(grid.Owner, grid.Comp, worldPos, out var tileRef))
                continue;

            if (!ZLevelOpeningCache.IsOpeningTile(tileRef.Tile, _tileDef))
                return false;

            open = true;
        }

        return open;
    }

    private bool HasLineOfSight(
        List<Entity<MapGridComponent>> grids,
        Dictionary<Vector2i, bool> cache,
        Vector2i from,
        Vector2i to)
    {
        if (from == to)
            return true;

        var dx = Math.Abs(to.X - from.X);
        var dy = Math.Abs(to.Y - from.Y);
        var stepX = from.X < to.X ? 1 : -1;
        var stepY = from.Y < to.Y ? 1 : -1;
        var error = dx - dy;
        var x = from.X;
        var y = from.Y;

        while (true)
        {
            var doubledError = error * 2;

            if (doubledError > -dy)
            {
                error -= dy;
                x += stepX;
            }

            if (doubledError < dx)
            {
                error += dx;
                y += stepY;
            }

            if (x == to.X && y == to.Y)
                return true;

            if (TileHasOccluder(grids, cache, new Vector2i(x, y)))
                return false;
        }
    }

    private bool TileHasOccluder(
        List<Entity<MapGridComponent>> grids,
        Dictionary<Vector2i, bool> cache,
        Vector2i worldTile)
    {
        if (cache.TryGetValue(worldTile, out var cached))
            return cached;

        var worldPos = new Vector2(worldTile.X + 0.5f, worldTile.Y + 0.5f);
        var occluded = false;

        foreach (var grid in grids)
        {
            var indices = _map.WorldToTile(grid.Owner, grid.Comp, worldPos);
            var anchored = _map.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, indices);

            while (anchored.MoveNext(out var uid))
            {
                if (!_occluderQuery.TryComp(uid.Value, out var occluder) || !occluder.Enabled)
                    continue;

                occluded = true;
                break;
            }

            if (occluded)
                break;
        }

        cache[worldTile] = occluded;
        return occluded;
    }
}
