using System.Threading.Tasks;
using Godot;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public partial class EmpireInfoBoxTest
{
    private PackedScene _scene;
    private EmpireInfoBox _infoBox;
    private Empire _empire;
    private Star _capitalStar;
    private Star _colonyStar;

    [BeforeTest]
    public void Setup()
    {
        _scene = GD.Load<PackedScene>("res://UI/empire_info_box.tscn");
        _infoBox = _scene.Instantiate<EmpireInfoBox>();

        _capitalStar = new Star
        {
            StarName = "Sol Prime",
            StarPopulation = 75000,
            Position = new Vector2(100, 200)
        };

        _colonyStar = new Star
        {
            StarName = "Proxima Centauri",
            StarPopulation = 25000,
            Position = new Vector2(400, 600)
        };

        _empire = new Empire
        {
            EmpireName = "Terran Ascendancy",
            EmpireColor = new Color(0, 0.9f, 1.0f, 1.0f),
            HomeStar = _capitalStar
        };

        _empire.AddStar(_capitalStar);
        _empire.AddStar(_colonyStar);

        _empire.ResourceStockpiles[ResourceType.Food] = 1200;
        _empire.ProductionPerTick[ResourceType.Food] = 45;
        _empire.ResourceStockpiles[ResourceType.Ore] = 850;
        _empire.ProductionPerTick[ResourceType.Ore] = 30;
        _empire.ResourceStockpiles[ResourceType.Money] = 5000;
        _empire.ProductionPerTick[ResourceType.Money] = 150;
    }

    [AfterTest]
    public void TearDown()
    {
        if (GodotObject.IsInstanceValid(_infoBox) && !_infoBox.IsQueuedForDeletion())
        {
            _infoBox.Free();
        }
        if (GodotObject.IsInstanceValid(_capitalStar) && !_capitalStar.IsQueuedForDeletion())
        {
            _capitalStar.Free();
        }
        if (GodotObject.IsInstanceValid(_colonyStar) && !_colonyStar.IsQueuedForDeletion())
        {
            _colonyStar.Free();
        }
        if (GodotObject.IsInstanceValid(_empire) && !_empire.IsQueuedForDeletion())
        {
            _empire.Free();
        }
    }

    [TestCase]
    public void TestEmpireInfoBoxLoadsAndInstantiates()
    {
        AssertThat(_scene).IsNotNull();
        AssertThat(_infoBox).IsNotNull();
        AssertThat(_infoBox.Size.X).IsEqual(480.0f);
        AssertThat(_infoBox.Size.Y).IsEqual(600.0f);
        AssertThat(_infoBox.CustomMinimumSize.X).IsEqual(360.0f);
        AssertThat(_infoBox.CustomMinimumSize.Y).IsEqual(420.0f);
    }

    [TestCase]
    public void TestBackgroundNinePatchConfiguration()
    {
        var bg = _infoBox.GetNodeOrNull<NinePatchRect>("Background");
        AssertThat(bg).IsNotNull();
        AssertThat(bg.Texture).IsNotNull();

        // 24px patch margins matching 9-slice standard
        AssertThat(bg.PatchMarginLeft).IsEqual(24);
        AssertThat(bg.PatchMarginTop).IsEqual(24);
        AssertThat(bg.PatchMarginRight).IsEqual(24);
        AssertThat(bg.PatchMarginBottom).IsEqual(24);

        // Tile Fit axis stretch mode
        AssertThat(bg.AxisStretchHorizontal).IsEqual(NinePatchRect.AxisStretchMode.TileFit);
        AssertThat(bg.AxisStretchVertical).IsEqual(NinePatchRect.AxisStretchMode.TileFit);

        // Mouse filter Pass
        AssertThat(bg.MouseFilter).IsEqual(Control.MouseFilterEnum.Pass);
    }

    [TestCase]
    public void TestContentMarginPaddingAndClearance()
    {
        var contentMargin = _infoBox.GetNodeOrNull<MarginContainer>("Background/ContentMargin");
        AssertThat(contentMargin).IsNotNull();

        // Horizontal and bottom margins >= patch margin (24px)
        AssertThat(contentMargin.GetThemeConstant("margin_left")).IsGreaterEqual(24);
        AssertThat(contentMargin.GetThemeConstant("margin_right")).IsGreaterEqual(24);
        AssertThat(contentMargin.GetThemeConstant("margin_bottom")).IsGreaterEqual(24);

        // Top margin >= 44px to clear close button (Y: 10..34)
        AssertThat(contentMargin.GetThemeConstant("margin_top")).IsGreaterEqual(44);
    }

    [TestCase]
    public void TestDisplayEmpireBindsData()
    {
        _infoBox._Ready();
        _infoBox.DisplayEmpire(_empire);

        AssertThat(_infoBox.CurrentEmpire).IsEqual(_empire);

        var nameLabel = _infoBox.GetNodeOrNull<Label>("%NameLabel");
        AssertThat(nameLabel).IsNotNull();
        AssertThat(nameLabel.Text).IsEqual("TERRAN ASCENDANCY");

        var capitalLabel = _infoBox.GetNodeOrNull<Label>("%CapitalLabel");
        AssertThat(capitalLabel).IsNotNull();
        AssertThat(capitalLabel.Text).Contains("SOL PRIME");

        var territoryLabel = _infoBox.GetNodeOrNull<Label>("%TerritoryLabel");
        AssertThat(territoryLabel).IsNotNull();
        AssertThat(territoryLabel.Text).Contains("2 SYSTEMS");

        var popValueLabel = _infoBox.GetNodeOrNull<Label>("%PopValueLabel");
        AssertThat(popValueLabel).IsNotNull();
        AssertThat(popValueLabel.Text).Contains("100,000");

        var entityTypeLabel = _infoBox.GetNodeOrNull<Label>("%EntityTypeLabel");
        AssertThat(entityTypeLabel).IsNotNull();
        AssertThat(entityTypeLabel.Text).IsEqual("EMPIRE");

        var foodLabel = _infoBox.GetNodeOrNull<Label>("%FoodValueLabel");
        AssertThat(foodLabel).IsNotNull();
        AssertThat(foodLabel.Text).Contains("1,200");
        AssertThat(foodLabel.Text).Contains("+45/mo");

        var oreLabel = _infoBox.GetNodeOrNull<Label>("%OreValueLabel");
        AssertThat(oreLabel).IsNotNull();
        AssertThat(oreLabel.Text).Contains("850");
        AssertThat(oreLabel.Text).Contains("+30/mo");

        var creditsLabel = _infoBox.GetNodeOrNull<Label>("%CreditsValueLabel");
        AssertThat(creditsLabel).IsNotNull();
        AssertThat(creditsLabel.Text).Contains("5,000");
        AssertThat(creditsLabel.Text).Contains("+150/mo");

        var starsList = _infoBox.GetNodeOrNull<VBoxContainer>("%StarsList");
        AssertThat(starsList).IsNotNull();
        AssertThat(starsList.GetChildCount()).IsEqual(2);
    }

    [TestCase]
    public void TestFocusCapitalButton()
    {
        var camera = new CameraController();
        camera._Ready();

        _infoBox._Ready();
        _infoBox.DisplayEmpire(_empire);

        var focusCapBtn = _infoBox.GetNodeOrNull<Button>("%FocusCapitalButton");
        AssertThat(focusCapBtn).IsNotNull();

        focusCapBtn.EmitSignal(Button.SignalName.Pressed);

        AssertThat(camera.Position).IsEqual(_capitalStar.GlobalPosition);

        camera.Free();
    }

    [TestCase]
    public void TestEmpiresListCreatesInteractiveButtons()
    {
        var empiresListScene = GD.Load<PackedScene>("res://UI/empires_list.tscn");
        AssertThat(empiresListScene).IsNotNull();

        var empiresList = empiresListScene.Instantiate<EmpiresList>();
        AssertThat(empiresList).IsNotNull();

        empiresList._Ready();
        empiresList.AddEmpire(_empire);

        var container = empiresList.GetNodeOrNull<VBoxContainer>("%EmpiresContainer");
        AssertThat(container).IsNotNull();
        AssertThat(container.GetChildCount()).IsEqual(1);

        var button = container.GetChild<Button>(0);
        AssertThat(button).IsNotNull();
        AssertThat(button.Text).Contains("Terran Ascendancy");
        AssertThat(button.Text).Contains("[2]");

        empiresList._ExitTree();
        empiresList.Free();
    }

    [TestCase]
    public void TestActiveConstructionQueueUpdatesLive()
    {
        _infoBox._Ready();
        _infoBox.DisplayEmpire(_empire);

        var queueList = _infoBox.GetNodeOrNull<VBoxContainer>("%BuildQueueList");
        AssertThat(queueList).IsNotNull();

        // Initially empty
        AssertThat(queueList.GetChildCount()).IsEqual(1); // "• Industrial queue idle"

        // Queue an improvement
        var farm = new ImprovementResource
        {
            ImprovementName = "Orbital Hydroponics",
            BuildTime = 3
        };
        farm.BuildCost[ResourceType.Money] = 100;
        _empire.ResourceStockpiles[ResourceType.Money] = 500;

        _empire.QueueImprovement(farm, _capitalStar);

        // Advance tick to begin construction
        _empire.UpdateTick(1);

        // Trigger EmpireInfoBox process to detect the queue change
        _infoBox._Process(0.016);

        // The queue should now have the active project
        AssertThat(queueList.GetChildCount()).IsEqual(1);
        var projectHBox = queueList.GetChild<HBoxContainer>(0);
        AssertThat(projectHBox).IsNotNull();
        var projectBtn = projectHBox.GetChild<Button>(0);
        AssertThat(projectBtn).IsNotNull();
        AssertThat(projectBtn.Text).Contains("Orbital Hydroponics");
        AssertThat(projectBtn.Text).Contains("Sol Prime");
        AssertThat(projectBtn.Text).Contains("2m left");
    }

    [TestCase]
    public void TestEmpireChronicleRendersAndFiltersByPriority()
    {
        var previousManager = ChronicleManager.Instance;
        var testManager = new ChronicleManager();
        testManager.InitializeDatabase("Data Source=EmpireInfoBoxChronicleTest;Mode=Memory;Cache=Shared");
        ChronicleManager.SetInstanceForTesting(testManager);

        try
        {
            ChronicleEvent.Create(EventCategory.Political, "Empire Founded", EventPriority.High)
                .Involving(_empire, isPrimary: true)
                .Involving(_capitalStar)
                .WithTemplate("{empire} was established at {star}.")
                .Record();

            ChronicleEvent.Create(EventCategory.Economic, "Minor Audit", EventPriority.Low)
                .Involving(_empire, isPrimary: true)
                .WithTemplate("{empire} completed routine audit.")
                .Record();

            _infoBox._Ready();
            _infoBox.DisplayEmpire(_empire);

            var chronicleList = _infoBox.GetNodeOrNull<VBoxContainer>("%ChronicleList");
            var filterBtn = _infoBox.GetNodeOrNull<Button>("%ChronicleFilterButton");
            AssertThat(chronicleList).IsNotNull();
            AssertThat(filterBtn).IsNotNull();

            // Default CondensedHigh shows only High priority as RichTextLabel with BBCode link
            AssertThat(chronicleList.GetChildCount()).IsEqual(1);
            var highEntry = chronicleList.GetChild(0) as RichTextLabel;
            AssertThat(highEntry).IsNotNull();
            AssertThat(highEntry.BbcodeEnabled).IsTrue();
            AssertThat(highEntry.Text).Contains("Empire Founded");
            AssertThat(highEntry.Text).Contains($"[url=entity:{_capitalStar.ChronicleId}]");

            // Clicking the star hyperlink opens StarInfoBox for _capitalStar
            highEntry.EmitSignal(RichTextLabel.SignalName.MetaClicked, $"entity:{_capitalStar.ChronicleId}");
            var openedStarBox = StarInfoBox.Instance;
            AssertThat(openedStarBox).IsNotNull();
            AssertThat(openedStarBox.CurrentStar).IsEqual(_capitalStar);
            openedStarBox.Free();

            // Clicking inside ChronicleScroll must not start dragging the parent panel
            Vector2 initialPos = _infoBox.GlobalPosition;
            var leftPress = new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                Position = new Vector2(10, 5),
                GlobalPosition = new Vector2(10, 5)
            };
            _infoBox._GuiInput(leftPress);
            _infoBox._GuiInput(new InputEventMouseMotion
            {
                Position = new Vector2(120, 80),
                GlobalPosition = new Vector2(120, 80)
            });
            AssertThat(_infoBox.GlobalPosition).IsEqual(initialPos);

            // Pressing filter cycles to DetailedAll (both High and Low)
            filterBtn.EmitSignal(Button.SignalName.Pressed);
            AssertThat(chronicleList.GetChildCount()).IsEqual(2);
        }
        finally
        {
            testManager.CloseDatabase();
            testManager.Free();
            ChronicleManager.SetInstanceForTesting(previousManager);
        }
    }
}
