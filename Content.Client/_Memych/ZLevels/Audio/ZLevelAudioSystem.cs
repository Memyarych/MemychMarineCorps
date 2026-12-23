using System.Numerics;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.CCVar;
using Robust.Client.Audio;
using Robust.Shared;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Client._Memych.ZLevels.Audio;

public sealed partial class ZLevelAudioSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private SharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedTransformSystem _xformSys = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private float _maxRayLength;
    private float _perLevelAttenuationDb;
    private float _floorOcclusion;

    public override void Initialize()
    {
        base.Initialize();

        _audioSystem.ProcessStreamOverride += ProcessStreamZAware;
        _audioSystem.GetOcclusionOverride += GetOcclusionZAware;

        Subs.CVar(_cfg, CVars.AudioRaycastLength, value => _maxRayLength = value, true);
        Subs.CVar(_cfg, CCVars.ZLevelsAudioPerLevelAttenuation, value => _perLevelAttenuationDb = value, true);
        Subs.CVar(_cfg, CCVars.ZLevelsAudioFloorOcclusion, value => _floorOcclusion = value, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _audioSystem.ProcessStreamOverride -= ProcessStreamZAware;
        _audioSystem.GetOcclusionOverride -= GetOcclusionZAware;
    }

    /// <summary>
    /// Mirrors <c>Robust.Client.Audio.AudioSystem.ProcessStream</c>, extended with cross-Z-level audibility.
    /// This fully replaces the vanilla method (only one subscriber is permitted), so any upstream change to
    /// ProcessStream needs to be mirrored here too.
    /// </summary>
    private void ProcessStreamZAware(EntityUid entity, AudioComponent component, TransformComponent xform, MapCoordinates listener)
    {
        if (!component.Started)
        {
            component.Started = true;
            component.StartPlaying();
        }

        if (component.Global)
        {
            if (xform.MapID != MapId.Nullspace && listener.MapId != xform.MapID)
            {
                component.Gain = 0f;
                return;
            }

            component.Volume = component.Params.Volume;
            return;
        }

        var sameMap = listener.MapId == xform.MapID;
        var levelOffset = 0;
        EntityUid entityMapUid = default;
        EntityUid listenerMapUid = default;

        if (!sameMap)
        {
            if (xform.MapUid is not { } eMapUid || !_maps.TryGetMap(listener.MapId, out var lMapUid))
            {
                component.Gain = 0f;
                return;
            }

            entityMapUid = eMapUid;
            listenerMapUid = lMapUid.Value;

            if (!_zLevels.TryGetZLevelOffset(listenerMapUid, entityMapUid, out levelOffset) ||
                !IsWithinRenderedRange(levelOffset))
            {
                component.Gain = 0f;
                return;
            }
        }

        var parentUid = xform.ParentUid;
        Vector2 worldPos;
        component.Volume = component.Params.Volume - MathF.Abs(levelOffset) * _perLevelAttenuationDb;

        if ((component.Flags & AudioFlags.GridAudio) != 0x0)
            worldPos = _maps.GetGridPosition(parentUid);
        else
            worldPos = _xformSys.GetWorldPosition(entity);

        var delta = worldPos - listener.Position;
        var distance = delta.Length();

        if (_audioSystem.GetAudioDistance(distance) > component.MaxDistance)
        {
            component.Gain = 0f;
            return;
        }

        if (distance > 0f && distance < 0.01f)
        {
            worldPos = listener.Position;
            delta = Vector2.Zero;
            distance = 0f;
        }

        if ((component.Flags & AudioFlags.NoOcclusion) == AudioFlags.NoOcclusion)
            component.Occlusion = 0f;
        else if (sameMap)
            component.Occlusion = GetOcclusionZAware(listener, delta, distance, parentUid);
        else
            component.Occlusion = GetCrossLevelOcclusion(levelOffset, worldPos, entityMapUid, listener.Position, listenerMapUid);

        component.Position = worldPos;

        if (_physicsQuery.TryGetComponent(parentUid, out var physicsComp))
            component.Velocity = _physics.GetMapLinearVelocity(parentUid, physicsComp);
    }

    private float GetOcclusionZAware(MapCoordinates listener, Vector2 delta, float distance, EntityUid? ignoredEnt = null)
    {
        float occlusion = 0;

        if (distance > 0.1)
        {
            var rayLength = MathF.Min(distance, _maxRayLength);
            var ray = new CollisionRay(listener.Position, delta / distance, _audioSystem.OcclusionCollisionMask);
            occlusion = _physics.IntersectRayPenetration(listener.MapId, ray, rayLength, ignoredEnt);
        }

        return occlusion;
    }

    private float GetCrossLevelOcclusion(int levelOffset, Vector2 entityWorldPos, EntityUid entityMapUid, Vector2 listenerWorldPos, EntityUid listenerMapUid)
    {
        var opaque = levelOffset > 0
            ? _zLevels.HasOpaqueAbove(listenerWorldPos, listenerMapUid)
            : _zLevels.HasOpaqueAbove(entityWorldPos, entityMapUid);

        return opaque ? _floorOcclusion : 0f;
    }

    private static bool IsWithinRenderedRange(int levelOffset)
    {
        return levelOffset switch
        {
            > 0 => levelOffset <= SharedZLevelsSystem.MaxZLevelsAboveRendering,
            < 0 => -levelOffset <= SharedZLevelsSystem.MaxZLevelsBelowRendering,
            _ => true,
        };
    }
}