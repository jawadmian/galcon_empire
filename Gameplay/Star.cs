using System;
using Godot;
using Godot.Collections; // Required for Array<T>

public enum StarType
{
    YellowDwarf,
    RedDwarf,
    OrangeDwarf,
    BlueGiant,
    WhiteDwarf
}

public partial class Star : Node2D, IChronicleEntity
{
    // IChronicleEntity implementation
    public string ChronicleId => $"star:{StarName?.ToLowerInvariant().Replace(' ', '_') ?? Name}";
    public string ChronicleName => StarName ?? Name;
    public string ChronicleType => "star";
    public Vector2? WorldPosition => IsInsideTree() ? GlobalPosition : Position;

    private Label _myLabel;
    private Sprite2D _sprite;
    private string _starName = "Unnamed Star"; // Default name
    private Color _starNameColor = Colors.White; // Default color for the star's name label
    private StarType _starType = StarType.YellowDwarf;
    private Color _starColor = GetDefaultColor(StarType.YellowDwarf);

    // Population and growth parameters
    private int _population = 0;

    // Production map: ResourceType -> production amount per tick
    public Dictionary<ResourceType, int> ProductionPerTick { get; private set; } =
        new Dictionary<ResourceType, int>();

    public int MaxPopulation { get; set; } = 100000;
    public float GrowthRate { get; set; } = 0.01f; // Represents a factor, e.g., 1.01 for specific growth behavior.

    // Base biosphere food production so a star's baseline population never starves without farms
    [Export]
    public int BaseFoodProduction { get; set; } = 100;

    // Maximum number of improvements allowed in this star system
    [Export]
    public int MaxImprovements { get; set; } = 6;

    // System size (3..12), directly determining building slots and maximum population capacity
    [Export]
    public int SystemSize { get; set; } = 6;

    public const int MinSystemSize = 3;
    public const int MaxSystemSize = 12;
    public const int HomeSystemSize = 10;
    public const int PopulationPerSystemSize = 20000;
    public const int MinPopulationAfterColonistDeparture = 5000;
    public const int BuildingsRequiredForNextTechLevel = 3;
    public const int MaxTechLevel = 5;

    /// <summary>
    /// System technological development level (1..5). Having at least 3 installed improvements
    /// of Tier &gt;= L unlocks Tech Level L + 1 in this star system.
    /// </summary>
    public int TechLevel { get; private set; } = 1;

    /// <summary>
    /// Highest Shipyard tier installed in this star system (0 if no shipyard).
    /// </summary>
    public int MaxShipyardTechLevel { get; private set; } = 0;

    /// <summary>
    /// Returns true if this star has enough population to spare the requested colonists
    /// while keeping at least MinPopulationAfterColonistDeparture (5,000) citizens.
    /// </summary>
    public bool CanSupportColonistDeparture(int colonistCount) =>
        _population >= colonistCount + MinPopulationAfterColonistDeparture;

    /// <summary>
    /// Deducts up to requestedCount colonists from this star, never reducing population
    /// below MinPopulationAfterColonistDeparture. Returns the actual number taken.
    /// </summary>
    public int TakeColonists(int requestedCount)
    {
        if (requestedCount <= 0)
            return 0;

        int available = Math.Max(0, _population - MinPopulationAfterColonistDeparture);
        int taken = Math.Min(requestedCount, available);
        StarPopulation = _population - taken;
        return taken;
    }

    /// <summary>
    /// Sets the star's system size (clamped to 3..12) and scales both building slots
    /// (MaxImprovements) and maximum sustainable population (MaxPopulation) accordingly.
    /// </summary>
    public void SetSystemSize(int size)
    {
        SystemSize = Math.Clamp(size, MinSystemSize, MaxSystemSize);
        MaxImprovements = SystemSize;
        MaxPopulation = SystemSize * PopulationPerSystemSize;
        if (_population > MaxPopulation)
        {
            _population = MaxPopulation;
        }
    }

    // List of improvements on this star
    [Export]
    public Array<ImprovementResource> Improvements { get; set; } = new Array<ImprovementResource>();

    public bool HasFreeImprovementSlot => Improvements.Count < MaxImprovements;

    // Food consumed per tick by this star's population (1 Food per 100 population)
    public int FoodConsumptionPerTick => _population / 100;

    // Net food balance for this star: natural baseline + farms - population consumption
    public int NetFoodProductionPerTick => BaseFoodProduction + StarFoodProduction - FoodConsumptionPerTick;

    // Convenience property to check if star produces ships
    public bool HasShipyard => ProductionPerTick.TryGetValue(ResourceType.ShipyardProduction, out int spp) && spp > 0;

    // Owning empire reference
    public Empire OwningEmpire { get; set; }

    [Export]
    public StarType StarType
    {
        get => _starType;
        set => _starType = value;
    }

    [Export]
    public Color StarColor
    {
        get => _starColor;
        set
        {
            _starColor = value;
            ApplyStarColor();
        }
    }

    public static Color GetDefaultColor(StarType type) => type switch
    {
        StarType.YellowDwarf => new Color("ffe277"),
        StarType.RedDwarf    => new Color("ff6252"),
        StarType.OrangeDwarf => new Color("ffa726"),
        StarType.BlueGiant   => new Color("59c3ff"),
        StarType.WhiteDwarf  => new Color("ebf7ff"),
        _                    => Colors.White
    };

    public static string GetTypeName(StarType type) => type switch
    {
        StarType.YellowDwarf => "Yellow Dwarf (Class G)",
        StarType.RedDwarf    => "Red Dwarf (Class M)",
        StarType.OrangeDwarf => "Orange Dwarf (Class K)",
        StarType.BlueGiant   => "Blue Giant (Class O)",
        StarType.WhiteDwarf  => "White Dwarf (Class D)",
        _                    => "Unknown Star"
    };

    public void SetStarType(StarType type, Color? customColor = null)
    {
        _starType = type;
        _starColor = customColor ?? GetDefaultColor(type);
        ApplyStarColor();
    }

    public void ApplyStarColor()
    {
        if (_sprite != null && GodotObject.IsInstanceValid(_sprite))
        {
            _sprite.Modulate = _starColor;
        }
    }

    // Public property to set the name label color
    public Color StarNameColor
    {
        get => _starNameColor;
        set
        {
            _starNameColor = value;
            if (_myLabel != null) // If _myLabel is already initialized, update its color
            {
                _myLabel.SelfModulate = _starNameColor;
            }
        }
    }

    // Public property to set the name, can be set from the spawner
    public string StarName
    {
        get => _starName;
        set
        {
            _starName = value;
            if (_myLabel != null) // If _myLabel is already initialized, update it
            {
                _myLabel.Text = _starName;
            }
        }
    }

    // Public property to set the name, can be set from the spawner
    public int StarPopulation
    {
        get => _population;
        set
        {
            // Clamp the incoming population value
            if (value > MaxPopulation)
            {
                _population = MaxPopulation;
            }
            else if (value < 0)
            {
                _population = 0;
            }
            else
            {
                _population = value;
            }
        }
    }

    // Public property to set the name label color
    public int StarFoodProduction
    {
        get
        {
            ProductionPerTick.TryGetValue(ResourceType.Food, out int value);
            return value;
        }
    }

    // Public property for Ore Production
    public int StarOreProduction
    {
        get
        {
            ProductionPerTick.TryGetValue(ResourceType.Ore, out int value);
            return value;
        }
    }

    // Public property for Money Production
    public int StarMoneyProduction
    {
        get
        {
            ProductionPerTick.TryGetValue(ResourceType.Money, out int value);
            return value;
        }
    }

    // Public property for Shipyard Production (SPP)
    public int StarShipyardProduction
    {
        get
        {
            ProductionPerTick.TryGetValue(ResourceType.ShipyardProduction, out int value);
            return value;
        }
    }

    public void UpdateTick()
    {
        if (_population <= 0)
            return;

        int netFood = NetFoodProductionPerTick;
        int growthAmount = Math.Max(1, (int)(_population * GrowthRate));

        if (netFood > 0)
        {
            // Surplus food supports population growth
            StarPopulation += growthAmount;
        }
        else if (netFood < 0)
        {
            // Deficit shrinks population back toward sustainable baseline (never below BaseFoodProduction * 100)
            int baselinePopulation = BaseFoodProduction * 100;
            int nextPopulation = _population - growthAmount;
            StarPopulation = Math.Max(baselinePopulation, nextPopulation);
        }
        // If netFood == 0, population holds steady at carrying capacity
    }

    public override void _Ready()
    {
        _myLabel = GetNodeOrNull<Label>("%NameLabel") ?? GetNodeOrNull<Label>("InfoVBox/NameLabel");
        _sprite = GetNodeOrNull<Sprite2D>("%Sprite2D") ?? GetNodeOrNull<Sprite2D>("Sprite2D");

        if (_myLabel != null)
        {
            _myLabel.Text = _starName; // Set the text using the potentially updated StarName
            _myLabel.SelfModulate = _starNameColor; // Apply the initial or set color
        }

        ApplyStarColor();
    }

    public void AddImprovement(ImprovementResource improvement)
    {
        if (improvement == null)
            return;

        GD.Print($"Adding improvement to star: {improvement.ImprovementName}");
        Improvements.Add(improvement);
        RecalculateProduction();
    }

    public bool RemoveImprovement(ImprovementResource improvement)
    {
        if (improvement == null || !Improvements.Remove(improvement))
            return false;

        RecalculateProduction();
        return true;
    }

    /// <summary>
    /// Replaces an existing lower-tier improvement in-place with an upgraded tier,
    /// preserving the building slot count and recalculating system production and tech level.
    /// </summary>
    public bool UpgradeImprovement(ImprovementResource existingImprovement, ImprovementResource upgradedImprovement)
    {
        if (existingImprovement == null || upgradedImprovement == null)
            return false;

        int index = Improvements.IndexOf(existingImprovement);
        if (index < 0)
            return false;

        Improvements[index] = upgradedImprovement;
        RecalculateProduction();
        return true;
    }

    private void RecalculateProduction()
    {
        // Recalculate star productions by resetting the map and summing up all improvements
        ProductionPerTick.Clear();
        MaxShipyardTechLevel = 0;

        foreach (ImprovementResource entry in Improvements)
        {
            if (entry?.ResourceOutput == null)
                continue;

            bool isShipyard = entry.ResourceOutput.TryGetValue(ResourceType.ShipyardProduction, out int spp) && spp > 0;
            if (isShipyard && entry.Tier > MaxShipyardTechLevel)
            {
                MaxShipyardTechLevel = entry.Tier;
            }

            foreach (var kvp in entry.ResourceOutput)
            {
                ResourceType type = kvp.Key;
                int amount = kvp.Value;

                if (ProductionPerTick.ContainsKey(type))
                {
                    ProductionPerTick[type] += amount;
                }
                else
                {
                    ProductionPerTick[type] = amount;
                }
            }
        }

        RecalculateTechLevel();
    }

    private void RecalculateTechLevel()
    {
        int level = 1;
        while (level < MaxTechLevel)
        {
            int countAtOrAboveLevel = 0;
            foreach (ImprovementResource entry in Improvements)
            {
                if (entry != null && entry.Tier >= level)
                {
                    countAtOrAboveLevel++;
                }
            }

            if (countAtOrAboveLevel >= BuildingsRequiredForNextTechLevel)
            {
                level++;
            }
            else
            {
                break;
            }
        }
        TechLevel = level;
    }

    public void _on_area_2d_input_event(Viewport viewport, InputEvent @event, int shape_idx)
    {
        // Check if the input event is a left mouse button press
        if (
            @event is InputEventMouseButton mouseButtonEvent
            && mouseButtonEvent.Pressed
            && mouseButtonEvent.ButtonIndex == MouseButton.Left
        )
        {
            StarInfoBox.OpenForStar(this, this);
            GD.Print($"Star {StarName} selected. Improvements: {Improvements.Count}.");
        }
    }
}
