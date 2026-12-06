using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

public class GoapAdvisor : IAdvisor
{
    private Empire _empire;
    public Blackboard State { get; private set; } = new Blackboard();
    public List<GoapAction> AvailableActions { get; private set; } = new List<GoapAction>();
    public List<GoapGoal> Goals { get; private set; } = new List<GoapGoal>();

    private GoapPlanner _planner = new GoapPlanner();
    private Queue<GoapAction> _currentPlan;
    
    public bool IsPlanning { get; private set; } = false;

    public GoapAdvisor(Empire empire)
    {
        _empire = empire;
        
        // Dynamically add BuildImprovementAction for every loaded improvement
        // and UpgradeImprovementAction for every sequential tier pair
        if (EmpireManager.HasInstance)
        {
            foreach (var improvement in EmpireManager.Instance.AvailableImprovements)
            {
                AvailableActions.Add(new BuildImprovementAction(improvement));
            }
            foreach (var (fromImp, toImp) in EmpireManager.Instance.GetUpgradePairs())
            {
                AvailableActions.Add(new UpgradeImprovementAction(fromImp, toImp));
            }
        }

        // Dynamically add BuildColonyShipAction for every ship design with ShipAbility.Colonize
        bool addedColonyShipAction = false;
        if (FleetManager.HasInstance)
        {
            foreach (var design in FleetManager.Instance.GetDesignsWithAbility(ShipAbility.Colonize))
            {
                AvailableActions.Add(new BuildColonyShipAction(design));
                addedColonyShipAction = true;
            }
        }
        if (!addedColonyShipAction)
        {
            AvailableActions.Add(new BuildColonyShipAction());
        }

        AvailableActions.Add(new ColonizeAction());
        AvailableActions.Add(new ScrapShipAction());
        AvailableActions.Add(new ScrapImprovementAction());

        // Add goals: shipyard construction, expansion, deficit reduction, and stockpileable resource growth
        Goals.Add(new BuildShipyardGoal());
        Goals.Add(new ColonizeStarGoal());
        Goals.Add(new ReduceDeficitGoal());

        // Dynamically create a GrowResourceGoal for every stockpileable ResourceType
        foreach (ResourceType type in System.Enum.GetValues(typeof(ResourceType)))
        {
            if (type.IsStockpileable())
            {
                Goals.Add(new GrowResourceGoal(type, 15)); // Target production of 15
            }
        }
        // Register with AIManager for time-slicing
        if (AIManager.HasInstance)
        {
            AIManager.Instance.RegisterAdvisor(this);
        }
        else
        {
            GD.PushWarning("AIManager is not in the scene tree. GoapAdvisor will not receive UpdateAI ticks.");
        }
    }

    /// <summary>
    /// Called by the Empire on every game tick. 
    /// We use this purely to update our "sensors" (the Blackboard state).
    /// </summary>
    public void Recommend(Empire empire)
    {
        UpdateSensors();
    }

    private void UpdateSensors()
    {
        foreach (var kvp in _empire.ResourceStockpiles)
        {
            State.SetValue($"Stockpile_{kvp.Key}", kvp.Value);
        }
        foreach (var kvp in _empire.ProductionPerTick)
        {
            State.SetValue($"Production_{kvp.Key}", kvp.Value);
        }
        foreach (var kvp in _empire.UpkeepPerTick)
        {
            State.SetValue($"TotalUpkeep_{kvp.Key}", kvp.Value);
        }
        State.SetValue("OwnedStarsCount", _empire.OwnedStars.Count);

        int shipCount = 0;
        foreach (var fleet in _empire.OwnedFleets)
        {
            if (fleet != null && GodotObject.IsInstanceValid(fleet) && !fleet.IsQueuedForDeletion())
            {
                shipCount += fleet.Ships.Count;
            }
        }
        State.SetValue("ShipCount", shipCount);
        State.SetValue("HasScrappableShip", shipCount > 0);

        Ship scrapShipCandidate = _empire.GetMostExpensiveScrapCandidateShip();
        var scrapShipUpkeep = scrapShipCandidate?.GetUpkeepCost();
        foreach (ResourceType type in System.Enum.GetValues(typeof(ResourceType)))
        {
            if (!type.IsStockpileable())
                continue;
            long val = scrapShipUpkeep != null && scrapShipUpkeep.TryGetValue(type, out int u) ? u : 0;
            State.SetValue($"ScrappableShipUpkeep_{type}", val);
        }

        int installedImprovementsCount = 0;
        foreach (var star in _empire.OwnedStars)
        {
            if (star?.Improvements != null)
            {
                installedImprovementsCount += star.Improvements.Count;
            }
        }
        State.SetValue("InstalledImprovementsCount", installedImprovementsCount);
        State.SetValue("HasScrappableImprovement", installedImprovementsCount > 0);

        var (_, scrapImpCandidate) = _empire.GetMostExpensiveScrapCandidateImprovement();
        var scrapImpUpkeep = scrapImpCandidate?.GetUpkeepCost();
        foreach (ResourceType type in System.Enum.GetValues(typeof(ResourceType)))
        {
            if (!type.IsStockpileable())
                continue;
            long uVal = scrapImpUpkeep != null && scrapImpUpkeep.TryGetValue(type, out int u) ? u : 0;
            long oVal = scrapImpCandidate?.ResourceOutput != null && scrapImpCandidate.ResourceOutput.TryGetValue(type, out int o) ? o : 0;
            State.SetValue($"ScrappableImprovementUpkeep_{type}", uVal);
            State.SetValue($"ScrappableImprovementOutput_{type}", oVal);
        }

        bool hasShipyard = _empire.HasShipyard();
        int shipyardCapacity = 0;
        int availableBuildingSlots = 0;
        int maxStarTechLevel = 1;
        foreach (var star in _empire.OwnedStars)
        {
            if (star.TechLevel > maxStarTechLevel)
            {
                maxStarTechLevel = star.TechLevel;
            }
            if (star.ProductionPerTick.TryGetValue(ResourceType.ShipyardProduction, out int spp))
            {
                shipyardCapacity += spp;
            }
            int freeOnStar = star.MaxImprovements - (star.Improvements.Count + _empire.GetPendingImprovementsCount(star));
            if (freeOnStar > 0)
            {
                availableBuildingSlots += freeOnStar;
            }
        }
        State.SetValue("HasShipyard", hasShipyard);
        State.SetValue("ShipyardProduction", shipyardCapacity);
        State.SetValue("AvailableBuildingSlots", availableBuildingSlots);
        State.SetValue("MaxStarTechLevel", maxStarTechLevel);

        if (EmpireManager.HasInstance)
        {
            foreach (var (fromImp, toImp) in EmpireManager.Instance.GetUpgradePairs())
            {
                bool canUpgrade = _empire.GetUpgradeableStar(fromImp, toImp) != null;
                State.SetValue(UpgradeImprovementAction.GetSensorKey(fromImp), canUpgrade);
            }
        }

        bool hasColonyShip =
            _empire.HasFleetWithAbility(ShipAbility.Colonize)
            || _empire.HasShipPending(ShipAbility.Colonize);
        bool hasIdleColonyShip = _empire.GetIdleFleetsWithAbility(ShipAbility.Colonize).Count > 0;
        bool hasPopForColonyShip = HasShipyardWithColonyPopulation();
        bool hasUnownedStars =
            StarManager.HasInstance
            && StarManager.Instance.GetNearestUnownedStar(
                _empire.HomeStar?.WorldPosition ?? Vector2.Zero,
                _empire
            ) != null;

        State.SetValue("HasColonyShip", hasColonyShip);
        State.SetValue("HasIdleColonyShip", hasIdleColonyShip);
        State.SetValue("HasPopForColonyShip", hasPopForColonyShip);
        State.SetValue("HasUnownedStars", hasUnownedStars);
    }

    private bool HasShipyardWithColonyPopulation()
    {
        int requiredColonists = 5000;
        if (FleetManager.HasInstance)
        {
            var designs = FleetManager.Instance.GetDesignsWithAbility(ShipAbility.Colonize);
            if (designs.Count > 0)
            {
                requiredColonists = Empire.GetRequiredColonists(designs[0]);
            }
        }

        foreach (var star in _empire.OwnedStars)
        {
            if (star.HasShipyard && star.CanSupportColonistDeparture(requiredColonists))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Called by the AIManager periodically (Time Slicing).
    /// This prevents 100 AIs from all planning on the exact same frame.
    /// </summary>
    public void UpdateAI()
    {
        if (IsPlanning) return;

        if (_currentPlan != null && _currentPlan.Count > 0)
        {
            // Execute the next action in the plan
            var action = _currentPlan.Peek();
            
            // Re-check preconditions before executing to ensure the plan hasn't been invalidated
            if (action.CheckPreconditions(State))
            {
                bool actionCompleted = action.Perform(_empire, State);
                if (actionCompleted)
                {
                    // Action is fully executed, remove it from the queue
                    _currentPlan.Dequeue();
                }
                else
                {
                    // Action failed at execution time; clear plan so we replan cleanly next tick
                    _currentPlan = null;
                }
            }
            else
            {
                // Plan invalidated (e.g. resources stolen, target star destroyed)
                GD.Print($"GoapAdvisor for {_empire.EmpireName}: Plan invalidated. Action {action.GetType().Name} failed preconditions.");
                _currentPlan = null; 
            }
        }
        else
        {
            // No valid plan, formulate a new one
            FormulatePlanAsync();
        }
    }

    private async void FormulatePlanAsync()
    {
        IsPlanning = true;
        try
        {
            // Create a snapshot of the current state for the background thread
            var planningState = State.Clone();

            // 1. Collect all valid, unachieved goals and sort by priority descending
            var candidateGoals = new List<GoapGoal>();
            foreach (var goal in Goals)
            {
                goal.UpdatePriority(planningState);
                if (goal.IsValid(planningState) && !goal.IsAchieved(planningState) && goal.Priority > 0f)
                {
                    candidateGoals.Add(goal);
                }
            }
            candidateGoals.Sort((a, b) => b.Priority.CompareTo(a.Priority));

            // 2. Try planning goals in priority order so an unaffordable top goal
            //    gracefully falls back to actionable economic/expansion goals
            foreach (var goal in candidateGoals)
            {
                Queue<GoapAction> plan = await Task.Run(() => _planner.Plan(planningState, goal, AvailableActions));

                if (plan != null && plan.Count > 0)
                {
                    _currentPlan = plan;
                    GD.Print($"GoapAdvisor for {_empire.EmpireName}: Found plan for {goal.GetType().Name} with {plan.Count} steps.");
                    break;
                }
            }
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"GoapAdvisor for {_empire.EmpireName}: Exception in FormulatePlanAsync: {ex}");
        }
        finally
        {
            IsPlanning = false;
        }
    }
}
