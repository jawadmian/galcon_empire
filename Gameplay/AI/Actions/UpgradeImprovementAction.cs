using System;
using System.Collections.Generic;

/// <summary>
/// GOAP action that upgrades an existing installed facility in-place to the next tier
/// by paying only the difference in build costs and consuming no extra building slot.
/// </summary>
public class UpgradeImprovementAction : GoapAction
{
    private readonly ImprovementResource _from;
    private readonly ImprovementResource _to;
    private readonly Dictionary<ResourceType, int> _upgradeCost;
    private readonly string _sensorKey;

    public UpgradeImprovementAction(ImprovementResource from, ImprovementResource to)
    {
        _from = from ?? throw new ArgumentNullException(nameof(from));
        _to = to ?? throw new ArgumentNullException(nameof(to));
        _upgradeCost = ImprovementResource.GetUpgradeCost(from, to);
        _sensorKey = GetSensorKey(from);
        Cost = ImprovementResource.GetUpgradeBuildTime(from, to);
    }

    public static string GetSensorKey(ImprovementResource from)
    {
        return $"HasUpgradeable_{from.GetEffectiveFamilyId()}_T{from.Tier}";
    }

    public override bool CheckPreconditions(Blackboard state)
    {
        if (state.GetValue<int>("OwnedStarsCount", 0) <= 0)
            return false;

        if (state.GetValue<int>("MaxStarTechLevel", 1) < _to.RequiredTechLevel)
            return false;

        if (!state.GetValue<bool>(_sensorKey, false))
            return false;

        foreach (var cost in _upgradeCost)
        {
            long currentStockpile = state.GetValue<long>($"Stockpile_{cost.Key}", 0);
            if (currentStockpile < cost.Value)
                return false;
        }

        return true;
    }

    public override void ApplyEffects(Blackboard state)
    {
        foreach (var cost in _upgradeCost)
        {
            long currentStockpile = state.GetValue<long>($"Stockpile_{cost.Key}", 0);
            state.SetValue($"Stockpile_{cost.Key}", currentStockpile - cost.Value);
        }

        foreach (ResourceType type in Enum.GetValues(typeof(ResourceType)))
        {
            int fromOut = _from.ResourceOutput != null && _from.ResourceOutput.TryGetValue(type, out int fo) ? fo : 0;
            int toOut = _to.ResourceOutput != null && _to.ResourceOutput.TryGetValue(type, out int to) ? to : 0;
            int deltaOut = toOut - fromOut;

            if (type.IsStockpileable())
            {
                var fromUpkeep = _from.GetUpkeepCost();
                var toUpkeep = _to.GetUpkeepCost();
                int fromU = fromUpkeep.TryGetValue(type, out int fu) ? fu : 0;
                int toU = toUpkeep.TryGetValue(type, out int tu) ? tu : 0;
                int netDelta = deltaOut - (toU - fromU);
                if (netDelta != 0)
                {
                    long curProd = state.GetValue<long>($"Production_{type}", 0);
                    state.SetValue($"Production_{type}", curProd + netDelta);
                }
            }
            else if (deltaOut != 0)
            {
                long curProd = state.GetValue<long>($"Production_{type}", 0);
                state.SetValue($"Production_{type}", curProd + deltaOut);
                if (type == ResourceType.ShipyardProduction && toOut > 0)
                {
                    state.SetValue("HasShipyard", true);
                }
            }
        }

        // Consume this upgrade candidate in planning state so the planner doesn't chain it infinitely
        state.SetValue(_sensorKey, false);
    }

    public override bool Perform(Empire empire, Blackboard state)
    {
        if (empire == null)
            return false;

        Star target = empire.GetUpgradeableStar(_from, _to);
        if (target == null)
            return false;

        return empire.QueueUpgrade(_to, target, _from);
    }
}
