using Content.Server._Memych.ZLevels.Core;

namespace Content.Server._RMC14.Power;

public sealed partial class RMCPowerSystem
{
    private void SubscribeZLevelPowerEvents()
    {
        SubscribeLocalEvent<ZLevelMapNetworkUpdatedEvent>(OnZLevelNetworkUpdated);
    }

    private void OnZLevelNetworkUpdated(ref ZLevelMapNetworkUpdatedEvent args)
    {
        RecalculatePower();
    }
}
