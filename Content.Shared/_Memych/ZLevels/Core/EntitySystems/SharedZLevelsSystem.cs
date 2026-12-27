using System.Diagnostics.CodeAnalysis;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.Actions;
using Content.Shared.CCVar;
using Content.Shared.Popups;
using Content.Shared.Toggleable;
using JetBrains.Annotations;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem : EntitySystem
{
    [Dependency] private INetManager _net = null!;
    [Dependency] private IGameTiming _timing = null!;
    [Dependency] private IConfigurationManager _config = null!;

    [Dependency] private SharedPhysicsSystem _physicsSystem = null!;
    [Dependency] private SharedTransformSystem _transform = null!;
    [Dependency] private SharedActionsSystem _actions = null!;
    [Dependency] private EntityLookupSystem _lookup = null!;
    [Dependency] private SharedMapSystem _map = null!;
    [Dependency] private SharedPopupSystem _popup = null!;

    [Dependency] protected EntityQuery<ZPhysicsComponent> ZPhysicsQuery = default!;

    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;

    [Dependency] private EntityQuery<ZLevelMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLevelMapNetworkComponent> _zNetworkQuery = default!;
    [Dependency] private EntityQuery<ZLevelHighGroundComponent> _zHighGroundQuery = default!;

    private bool _clientSimulation;
    private TimeSpan _fixedTimestep;

    public override void Initialize()
    {
        base.Initialize();

        // Activation
        SubscribeLocalEvent<ZPhysicsComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ZPhysicsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ZPhysicsComponent, AnchorStateChangedEvent>(OnAnchorStateChanged);
        SubscribeLocalEvent<ZPhysicsComponent, PhysicsBodyTypeChangedEvent>(OnPhysicsBodyTypeChanged);
        SubscribeLocalEvent<ZPhysicsComponent, EntParentChangedMessage>(OnParentChanged);

        // Movement
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<ZPhysicsComponent, MoveEvent>(OnMoveEvent);
        SubscribeLocalEvent<ZPhysicsComponent, ZLevelMapMoveEvent>(OnZLevelMapMove);

        // View
        SubscribeLocalEvent<ZLevelViewerComponent, ToggleActionEvent>(OnToggleLook);
        InitViewKeybinds();

        _config.OnValueChanged(CCVars.ZLevelsPhysicsClientSimulation, i => _clientSimulation = i, true);
        _config.OnValueChanged(CCVars.ZLevelsPhysicsTickRate, i => _fixedTimestep = TimeSpan.FromSeconds(1d / i), true);

        // Rendering limits are replicated, so client and server agree on which levels need PVS eyes.
        _config.OnValueChanged(CCVars.ZLevelsRenderingMaxZLevelsBelowRendering,
            i => MaxZLevelsBelowRendering = Math.Max(0, i), true);
        _config.OnValueChanged(CCVars.ZLevelsRenderingMaxZLevelsAboveRendering,
            i => MaxZLevelsAboveRendering = Math.Max(0, i), true);
    }
}