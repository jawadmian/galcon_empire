using System;
using System.IO;
using Godot;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public partial class ChronicleModalTest
{
    private string _dbPath;
    private ChronicleManager _testManager;
    private ChronicleManager _previousManager;

    [BeforeTest]
    public void Setup()
    {
        _previousManager = ChronicleManager.Instance;
        _dbPath = null;
        _testManager = new ChronicleManager();
        _testManager.InitializeDatabase("Data Source=ChronicleModalTest;Mode=Memory;Cache=Shared");
        ChronicleManager.SetInstanceForTesting(_testManager);
        ChroniclePanelHelper.EnsureDefaultBindings(_testManager);
    }

    [AfterTest]
    public void TearDown()
    {
        if (ChronicleModal.Instance != null && GodotObject.IsInstanceValid(ChronicleModal.Instance))
        {
            ChronicleModal.Instance.Free();
        }
        if (EmpireInfoBox.Instance != null && GodotObject.IsInstanceValid(EmpireInfoBox.Instance))
        {
            EmpireInfoBox.Instance.Free();
        }
        if (StarInfoBox.Instance != null && GodotObject.IsInstanceValid(StarInfoBox.Instance))
        {
            StarInfoBox.Instance.Free();
        }

        _testManager?.CloseDatabase();
        _testManager?.Free();
        ChronicleManager.SetInstanceForTesting(_previousManager);

        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [TestCase]
    public void TestExpandButtonOpensSingleModalAndNavigatesHyperlinksWithHistory()
    {
        var empire = new Empire { EmpireName = "Aurelian Imperium", EmpireColor = Colors.Gold };
        var star = new Star { StarName = "Vega" };
        empire.AddStar(star);

        var design = new ShipDesignResource { DesignId = "scout_v1", DesignName = "Scout", Speed = 50f };
        var ship = new Ship(design) { ShipName = "Pathfinder", ClassName = "Scout-Class" };
        var fleet = new Fleet();
        fleet.Initialize(empire, star, ship);

        _testManager.RegisterEntityResolver("empire", id => id == empire.ChronicleId ? empire : null);
        _testManager.RegisterEntityResolver("star", id => id == star.ChronicleId ? star : null);
        _testManager.RegisterEntityResolver("ship", id => id == ship.ChronicleId ? ship : null);

        // Empire event linking to Star; Star event linking to Ship; Ship event
        ChronicleEvent.Create(EventCategory.Political, "Star Claimed")
            .AtTick(1)
            .WithPriority(EventPriority.High)
            .Involving(empire, isPrimary: true)
            .Involving(star)
            .WithTemplate("{empire} claimed {star}.")
            .Record();
        ChronicleEvent.Create(EventCategory.Military, "Ship Launched")
            .AtTick(2)
            .WithPriority(EventPriority.High)
            .Involving(star, isPrimary: true)
            .Involving(ship)
            .WithTemplate("{star} launched {ship}.")
            .Record();
        ChronicleEvent.Create(EventCategory.General, "Maiden Voyage")
            .AtTick(3)
            .WithPriority(EventPriority.Normal)
            .Involving(ship, isPrimary: true)
            .WithTemplate("{ship} departed dock.")
            .Record();

        var root = new Control();

        // 1. Open EmpireInfoBox and click EXPAND button
        var empireBox = EmpireInfoBox.OpenForEmpire(empire, root);
        AssertThat(empireBox).IsNotNull();
        empireBox._Ready();
        var expandBtn = empireBox.GetNodeOrNull<Button>("%ChronicleExpandButton");
        AssertThat(expandBtn).IsNotNull();

        expandBtn.EmitSignal(Button.SignalName.Pressed);

        var modal = ChronicleModal.Instance;
        AssertThat(modal).IsNotNull();
        modal._Ready();
        AssertThat(modal.CurrentTargetId).IsEqual(empire.ChronicleId);
        AssertThat(modal.CanGoBack).IsFalse();
        AssertThat(modal.CanGoForward).IsFalse();

        // 2. Click Star hyperlink inside modal's ChronicleList -> navigates within same modal
        var modalList = modal.GetNodeOrNull<VBoxContainer>("%ChronicleList");
        AssertThat(modalList.GetChildCount()).IsEqual(1);
        var empEntry = modalList.GetChild(0) as RichTextLabel;
        AssertThat(empEntry).IsNotNull();
        empEntry.EmitSignal(RichTextLabel.SignalName.MetaClicked, $"entity:{star.ChronicleId}");

        AssertThat(ChronicleModal.Instance).IsSame(modal);
        AssertThat(modal.CurrentTargetId).IsEqual(star.ChronicleId);
        AssertThat(modal.CanGoBack).IsTrue();
        AssertThat(modal.CanGoForward).IsFalse();

        // 3. Click Ship hyperlink inside Star's feed -> navigates to Ship
        var starEntry = modalList.GetChild(0) as RichTextLabel;
        AssertThat(starEntry).IsNotNull();
        starEntry.EmitSignal(RichTextLabel.SignalName.MetaClicked, $"entity:{ship.ChronicleId}");

        AssertThat(modal.CurrentTargetId).IsEqual(ship.ChronicleId);
        AssertThat(modal.HistoryCount).IsEqual(3);
        AssertThat(modal.HistoryIndex).IsEqual(2);

        // 4. Back -> Star -> Back -> Empire -> Forward -> Star
        var backBtn = modal.GetNodeOrNull<Button>("%BackButton");
        var forwardBtn = modal.GetNodeOrNull<Button>("%ForwardButton");

        backBtn.EmitSignal(Button.SignalName.Pressed);
        AssertThat(modal.CurrentTargetId).IsEqual(star.ChronicleId);
        AssertThat(modal.CanGoBack).IsTrue();
        AssertThat(modal.CanGoForward).IsTrue();

        backBtn.EmitSignal(Button.SignalName.Pressed);
        AssertThat(modal.CurrentTargetId).IsEqual(empire.ChronicleId);
        AssertThat(modal.CanGoBack).IsFalse();
        AssertThat(modal.CanGoForward).IsTrue();

        forwardBtn.EmitSignal(Button.SignalName.Pressed);
        AssertThat(modal.CurrentTargetId).IsEqual(star.ChronicleId);
        AssertThat(modal.CanGoBack).IsTrue();
        AssertThat(modal.CanGoForward).IsTrue();

        fleet.Free();
        empire.Free();
        star.Free();
        root.Free();
    }

    [TestCase]
    public void TestModalFiltersAndCollapsibleEntityTree()
    {
        var star = new Star { StarName = "Altair" };
        _testManager.RegisterEntityResolver("star", id => id == star.ChronicleId ? star : null);

        ChronicleEvent.Create(EventCategory.Economic, "Mine Built")
            .AtTick(1)
            .WithPriority(EventPriority.Low)
            .Involving(star, isPrimary: true)
            .WithTemplate("Mine built at {star}.")
            .Record();
        ChronicleEvent.Create(EventCategory.Political, "Colony Founded")
            .AtTick(2)
            .WithPriority(EventPriority.High)
            .Involving(star, isPrimary: true)
            .WithTemplate("Colony founded at {star}.")
            .Record();

        var root = new Control();
        var modal = ChronicleModal.OpenForEntity(star, root);
        AssertThat(modal).IsNotNull();
        modal._Ready();

        var modalList = modal.GetNodeOrNull<VBoxContainer>("%ChronicleList");
        AssertThat(modalList.GetChildCount()).IsEqual(2);

        // Filter by Political category -> 1 entry
        var categoryBtn = modal.GetNodeOrNull<OptionButton>("%CategoryFilterButton");
        int politicalIndex = (int)EventCategory.Political + 1;
        categoryBtn.EmitSignal(OptionButton.SignalName.ItemSelected, politicalIndex);
        AssertThat(modalList.GetChildCount()).IsEqual(1);

        // Reset category to All, cycle priority filter -> CondensedHigh shows 1 High entry
        categoryBtn.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
        AssertThat(modalList.GetChildCount()).IsEqual(2);

        var priorityBtn = modal.GetNodeOrNull<Button>("%PriorityFilterButton");
        // DetailedAll -> DetailedNormalPlus -> DetailedLow -> CondensedHigh
        priorityBtn.EmitSignal(Button.SignalName.Pressed);
        priorityBtn.EmitSignal(Button.SignalName.Pressed);
        priorityBtn.EmitSignal(Button.SignalName.Pressed);
        AssertThat(modalList.GetChildCount()).IsEqual(1);

        // Verify collapsible entity tree sections exist
        var tree = modal.GetNodeOrNull<Tree>("%EntityTree");
        AssertThat(tree).IsNotNull();
        TreeItem treeRoot = tree.GetRoot();
        AssertThat(treeRoot).IsNotNull();
        AssertThat(treeRoot.GetChildCount()).IsEqual(3); // Empires, Star Systems, Active Fleets

        star.Free();
        root.Free();
    }
}
