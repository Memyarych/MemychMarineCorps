using System;
using Content.Shared._Memych.Input;
using Content.Shared._Memych.ZLevels.Core.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    private void InitViewKeybinds()
    {
        SubscribeAllEvent<ZLevelLookRequestEvent>(OnZLevelLookRequest);

        if (!_net.IsClient)
            return;

        CommandBinds.Builder
            .Bind(MemychKeyFunctions.ZLevelLookUp, new ZLevelLookInputCmdHandler(RequestLookToggle, true))
            .Bind(MemychKeyFunctions.ZLevelLookDown, new ZLevelLookInputCmdHandler(RequestLookToggle, false))
            .Register<SharedZLevelsSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();

        if (_net.IsClient)
            CommandBinds.Unregister<SharedZLevelsSystem>();
    }

    private bool RequestLookToggle(ICommonSession? session, bool up)
    {
        if (session?.AttachedEntity is not { } ent || !TryComp<ZLevelViewerComponent>(ent, out var viewer))
            return false;

        var lookUp = up ? !viewer.LookUp : false;
        var lookDown = up ? false : !viewer.LookDown;

        if (lookUp == viewer.LookUp && lookDown == viewer.LookDown)
            return true;

        RaisePredictiveEvent(new ZLevelLookRequestEvent(lookUp, lookDown));
        return true;
    }

    private void OnZLevelLookRequest(ZLevelLookRequestEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } ent ||
            !TryComp(ent, out ZLevelViewerComponent? viewer))
        {
            return;
        }

        SetLookDirection((ent, viewer), ev.LookUp, ev.LookDown);
    }

    private sealed class ZLevelLookInputCmdHandler : InputCmdHandler
    {
        private readonly Func<ICommonSession?, bool, bool> _onPressed;
        private readonly bool _up;

        public ZLevelLookInputCmdHandler(Func<ICommonSession?, bool, bool> onPressed, bool up)
        {
            _onPressed = onPressed;
            _up = up;
        }

        public override bool FireOutsidePrediction => true;

        public override bool HandleCmdMessage(IEntityManager entManager, ICommonSession? session, IFullInputCmdMessage message)
        {
            if (message.State != BoundKeyState.Down)
                return false;

            return _onPressed(session, _up);
        }
    }
}

[Serializable, NetSerializable]
public sealed partial class ZLevelLookRequestEvent : EntityEventArgs
{
    public bool LookUp;
    public bool LookDown;

    public ZLevelLookRequestEvent()
    {
    }

    public ZLevelLookRequestEvent(bool lookUp, bool lookDown)
    {
        LookUp = lookUp;
        LookDown = lookDown;
    }
}
