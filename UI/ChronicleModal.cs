using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Single-instance modal Chronicle Archive window.
/// Displays an entity header, Back/Forward navigation history, priority and category filters,
/// a collapsible galactic entity tree on the left, and a hyperlinked Chronicle feed on the right.
/// Clicking any Chronicle hyperlink navigates within this modal instance.
/// </summary>
public partial class ChronicleModal : Control
{
    public static ChronicleModal Instance { get; private set; }

    private Button _backButton;
    private Button _forwardButton;
    private Button _closeButton;
    private Label _badgeLabel;
    private Label _entityTitleLabel;
    private Label _entitySubtitleLabel;
    private OptionButton _categoryFilterButton;
    private Button _priorityFilterButton;
    private Tree _entityTree;
    private VBoxContainer _chronicleList;

    private ChronicleViewMode _viewMode = ChronicleViewMode.DetailedAll;
    private EventCategory? _selectedCategory = null;

    private readonly List<string> _history = new List<string>();
    private int _historyIndex = -1;

    private string _currentTargetId;
    private int _lastChronicleCount = -1;
    private long _lastChronicleLatestId = -1;
    private bool _nodesCached;

    public string CurrentTargetId => _currentTargetId;
    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;
    public int HistoryCount => _history.Count;
    public int HistoryIndex => _historyIndex;

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _ExitTree()
    {
        if (Instance == this)
        {
            Instance = null;
        }

        if (TickManager.HasInstance)
        {
            TickManager.Instance.TickUpdateSignal -= OnTickUpdate;
        }
    }

    public override void _Ready()
    {
        EnsureNodesCached();

        ChroniclePanelHelper.ConfigureFilterButton(
            _priorityFilterButton,
            _viewMode,
            OnPriorityFilterPressed
        );

        ConfigureCategoryFilter();

        if (_backButton != null)
        {
            StyleNavButton(_backButton);
            _backButton.Pressed += GoBack;
        }

        if (_forwardButton != null)
        {
            StyleNavButton(_forwardButton);
            _forwardButton.Pressed += GoForward;
        }

        if (_closeButton != null)
        {
            _closeButton.Pressed += CloseModal;
        }

        if (_entityTree != null)
        {
            _entityTree.ItemSelected += OnTreeItemSelected;
        }

        if (TickManager.HasInstance)
        {
            TickManager.Instance.TickUpdateSignal += OnTickUpdate;
        }

        PopulateEntityTree();

        if (!string.IsNullOrEmpty(_currentTargetId))
        {
            RefreshCurrentTarget(forceReload: true);
        }
        UpdateNavigationButtons();
    }

    private void EnsureNodesCached()
    {
        if (_nodesCached)
            return;

        _backButton = GetNodeOrNull<Button>("%BackButton");
        _forwardButton = GetNodeOrNull<Button>("%ForwardButton");
        _closeButton = GetNodeOrNull<Button>("%CloseButton");
        _badgeLabel = GetNodeOrNull<Label>("%BadgeLabel");
        _entityTitleLabel = GetNodeOrNull<Label>("%EntityTitleLabel");
        _entitySubtitleLabel = GetNodeOrNull<Label>("%EntitySubtitleLabel");
        _categoryFilterButton = GetNodeOrNull<OptionButton>("%CategoryFilterButton");
        _priorityFilterButton = GetNodeOrNull<Button>("%PriorityFilterButton");
        _entityTree = GetNodeOrNull<Tree>("%EntityTree");
        _chronicleList = GetNodeOrNull<VBoxContainer>("%ChronicleList");
        _nodesCached = true;
    }

    private static void StyleNavButton(Button button)
    {
        var normalStyle = GD.Load<StyleBox>("res://UI/Styles/scifi_button_normal.tres");
        var hoverStyle = GD.Load<StyleBox>("res://UI/Styles/scifi_button_hover.tres");
        if (normalStyle != null)
        {
            button.AddThemeStyleboxOverride("normal", normalStyle);
            button.AddThemeStyleboxOverride("focus", normalStyle);
        }
        if (hoverStyle != null)
            button.AddThemeStyleboxOverride("hover", hoverStyle);
    }

    private void ConfigureCategoryFilter()
    {
        if (_categoryFilterButton == null)
            return;

        _categoryFilterButton.Clear();
        _categoryFilterButton.AddItem("ALL CATEGORIES", 0);
        int idx = 1;
        foreach (EventCategory cat in Enum.GetValues(typeof(EventCategory)))
        {
            _categoryFilterButton.AddItem(cat.ToString().ToUpperInvariant(), idx++);
        }
        _categoryFilterButton.Selected = 0;
        _categoryFilterButton.ItemSelected += OnCategorySelected;
    }

    public override void _Input(InputEvent @event)
    {
        if (Visible && @event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo && keyEvent.Keycode == Key.Escape)
        {
            CloseModal();
            GetViewport()?.SetInputAsHandled();
        }
    }

    public static ChronicleModal OpenForEntity(IChronicleEntity entity, Node contextNode)
    {
        if (entity == null || string.IsNullOrEmpty(entity.ChronicleId))
            return null;

        return OpenForTarget($"entity:{entity.ChronicleId}", contextNode);
    }

    public static ChronicleModal OpenForTombstone(ChronicleTombstone tombstone, Node contextNode)
    {
        if (tombstone == null || string.IsNullOrEmpty(tombstone.ChronicleId))
            return null;

        return OpenForTarget($"entity:{tombstone.ChronicleId}", contextNode);
    }

    public static ChronicleModal OpenForTarget(string linkTarget, Node contextNode)
    {
        string normalized = NormalizeEntityId(linkTarget);
        if (string.IsNullOrEmpty(normalized))
            return null;

        ChronicleModal modal = GetOrCreateModal(contextNode);
        if (modal == null)
            return null;

        modal.ResetAndNavigate(normalized);
        modal.PopulateEntityTree();
        modal.Show();
        modal.MoveToFront();
        return modal;
    }

    private static ChronicleModal GetOrCreateModal(Node contextNode)
    {
        if (Instance != null && GodotObject.IsInstanceValid(Instance) && !Instance.IsQueuedForDeletion())
        {
            return Instance;
        }

        var scene = GD.Load<PackedScene>("res://UI/chronicle_modal.tscn");
        if (scene == null)
        {
            GD.PrintErr("ChronicleModal: Failed to load res://UI/chronicle_modal.tscn");
            return null;
        }

        var modal = scene.Instantiate<ChronicleModal>();
        Instance = modal;
        Node parent = ResolveOverlayParent(contextNode);
        if (parent != null)
        {
            parent.AddChild(modal);
        }
        return modal;
    }

    private static Node ResolveOverlayParent(Node contextNode)
    {
        if (contextNode != null && GodotObject.IsInstanceValid(contextNode))
        {
            Node cur = contextNode;
            while (cur != null)
            {
                if (cur is CanvasLayer)
                    return cur;
                cur = cur.GetParent();
            }

            if (contextNode.IsInsideTree())
            {
                var treeRoot = contextNode.GetTree()?.CurrentScene;
                if (treeRoot != null)
                {
                    var hud = treeRoot.GetNodeOrNull<CanvasLayer>("CanvasLayer");
                    if (hud != null)
                        return hud;
                    return treeRoot;
                }
            }
        }

        if (EmpiresList.Instance != null && GodotObject.IsInstanceValid(EmpiresList.Instance))
            return EmpiresList.Instance.GetParent();

        return contextNode;
    }

    public void ResetAndNavigate(string entityIdOrLink)
    {
        _history.Clear();
        _historyIndex = -1;
        NavigateToTarget(entityIdOrLink, recordHistory: true);
    }

    public void NavigateToTarget(string linkTarget, bool recordHistory = true)
    {
        string normalized = NormalizeEntityId(linkTarget);
        if (string.IsNullOrEmpty(normalized))
            return;

        if (recordHistory)
        {
            if (_historyIndex >= 0 && _historyIndex < _history.Count &&
                string.Equals(_history[_historyIndex], normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_historyIndex + 1 < _history.Count)
            {
                _history.RemoveRange(_historyIndex + 1, _history.Count - (_historyIndex + 1));
            }
            _history.Add(normalized);
            _historyIndex = _history.Count - 1;
        }

        _currentTargetId = normalized;
        RefreshCurrentTarget(forceReload: true);
        UpdateNavigationButtons();
    }

    public void GoBack()
    {
        if (!CanGoBack)
            return;

        _historyIndex--;
        _currentTargetId = _history[_historyIndex];
        RefreshCurrentTarget(forceReload: true);
        UpdateNavigationButtons();
    }

    public void GoForward()
    {
        if (!CanGoForward)
            return;

        _historyIndex++;
        _currentTargetId = _history[_historyIndex];
        RefreshCurrentTarget(forceReload: true);
        UpdateNavigationButtons();
    }

    private void UpdateNavigationButtons()
    {
        if (_backButton != null)
            _backButton.Disabled = !CanGoBack;
        if (_forwardButton != null)
            _forwardButton.Disabled = !CanGoForward;
    }

    public void PopulateEntityTree()
    {
        EnsureNodesCached();
        if (_entityTree == null)
            return;

        _entityTree.Clear();
        TreeItem root = _entityTree.CreateItem();

        // Empires section
        var empires = EmpireManager.HasInstance && EmpireManager.Instance.SpawnedEmpires != null
            ? EmpireManager.Instance.SpawnedEmpires
            : new List<Empire>();
        TreeItem empiresSection = _entityTree.CreateItem(root);
        empiresSection.SetText(0, $"EMPIRES ({empires.Count})");
        empiresSection.SetCustomColor(0, new Color("8fa3bf"));
        empiresSection.SetSelectable(0, false);
        empiresSection.Collapsed = false;

        foreach (var empire in empires)
        {
            if (empire == null || !GodotObject.IsInstanceValid(empire))
                continue;
            TreeItem item = _entityTree.CreateItem(empiresSection);
            item.SetText(0, empire.EmpireName);
            item.SetCustomColor(0, empire.EmpireColor);
            item.SetMetadata(0, $"entity:{empire.ChronicleId}");
            if (string.Equals(_currentTargetId, empire.ChronicleId, StringComparison.OrdinalIgnoreCase))
                item.Select(0);
        }

        // Star Systems section
        var stars = StarManager.HasInstance
            ? StarManager.Instance.GetSpawnedStars()
            : new List<Star>();
        TreeItem starsSection = _entityTree.CreateItem(root);
        starsSection.SetText(0, $"STAR SYSTEMS ({stars.Count})");
        starsSection.SetCustomColor(0, new Color("8fa3bf"));
        starsSection.SetSelectable(0, false);
        starsSection.Collapsed = false;

        foreach (var star in stars)
        {
            if (star == null || !GodotObject.IsInstanceValid(star))
                continue;
            TreeItem item = _entityTree.CreateItem(starsSection);
            string ownerSuffix = star.OwningEmpire != null ? $" [{star.OwningEmpire.EmpireName}]" : "";
            item.SetText(0, $"{star.StarName}{ownerSuffix}");
            item.SetCustomColor(0, star.OwningEmpire?.EmpireColor ?? new Color("8fa3bf"));
            item.SetMetadata(0, $"entity:{star.ChronicleId}");
            if (string.Equals(_currentTargetId, star.ChronicleId, StringComparison.OrdinalIgnoreCase))
                item.Select(0);
        }

        // Active Fleets section (collapsed by default)
        var fleets = FleetManager.HasInstance
            ? FleetManager.Instance.ActiveFleets
            : new List<Fleet>();
        TreeItem fleetsSection = _entityTree.CreateItem(root);
        fleetsSection.SetText(0, $"ACTIVE FLEETS ({fleets.Count})");
        fleetsSection.SetCustomColor(0, new Color("8fa3bf"));
        fleetsSection.SetSelectable(0, false);
        fleetsSection.Collapsed = true;

        foreach (var fleet in fleets)
        {
            if (fleet == null || !GodotObject.IsInstanceValid(fleet))
                continue;
            TreeItem item = _entityTree.CreateItem(fleetsSection);
            string ownerPrefix = fleet.OwningEmpire != null ? $"{fleet.OwningEmpire.EmpireName} " : "";
            item.SetText(0, $"{ownerPrefix}{fleet.FleetName}");
            item.SetCustomColor(0, fleet.OwningEmpire?.EmpireColor ?? new Color("00e5ff"));
            item.SetMetadata(0, $"entity:{fleet.ChronicleId}");
            if (string.Equals(_currentTargetId, fleet.ChronicleId, StringComparison.OrdinalIgnoreCase))
            {
                fleetsSection.Collapsed = false;
                item.Select(0);
            }
        }
    }

    private void RefreshCurrentTarget(bool forceReload = false)
    {
        EnsureNodesCached();
        if (string.IsNullOrEmpty(_currentTargetId))
            return;

        if (forceReload)
        {
            _lastChronicleCount = -1;
            _lastChronicleLatestId = -1;
        }

        ChroniclePanelHelper.EnsureDefaultBindings();

        string linkTarget = $"entity:{_currentTargetId}";
        IChronicleEntity live = ChronicleManager.Instance?.ResolveEntity(linkTarget);
        ChronicleTombstone tombstone = live == null
            ? ChronicleManager.Instance?.GetTombstone(linkTarget)
            : null;

        UpdateHeader(live, tombstone);

        ChroniclePanelHelper.PopulateChronicleByEntityId(
            _chronicleList,
            _currentTargetId,
            _viewMode,
            "• No chronicle records match the active filter",
            this,
            ref _lastChronicleCount,
            ref _lastChronicleLatestId,
            limit: 200,
            categoryFilter: _selectedCategory,
            onLinkClicked: target => NavigateToTarget(target, recordHistory: true)
        );
    }

    private void UpdateHeader(IChronicleEntity live, ChronicleTombstone tombstone)
    {
        if (live != null)
        {
            string typeLabel = live switch
            {
                Empire => "EMPIRE",
                Star => "STAR SYSTEM",
                Fleet => "FLEET",
                Ship => "STARSHIP",
                _ => live.ChronicleType.ToUpperInvariant(),
            };
            string subtitle = live switch
            {
                Empire emp => $"Capital: {emp.HomeStar?.StarName ?? "None"}  •  {emp.OwnedStars.Count} Star(s)  •  Pop {ComputeEmpirePopulation(emp):N0}",
                Star star => $"Type: {Star.GetTypeName(star.StarType)}  •  Tech Lvl {star.TechLevel}  •  Owner: {star.OwningEmpire?.EmpireName ?? "Unclaimed"}",
                Fleet fleet => $"Empire: {fleet.OwningEmpire?.EmpireName ?? "Independent"}  •  {fleet.Ships.Count} Ship(s)  •  {fleet.State}",
                Ship ship => $"{ship.ClassName}  •  Commissioned {TickManager.FormatDate(ship.CommissionedTick)} at {ship.BuiltAtStarName}",
                _ => "Active Galactic Entity",
            };

            if (_badgeLabel != null)
                _badgeLabel.Text = $"CHRONICLE ARCHIVE  •  {typeLabel}";
            if (_entityTitleLabel != null)
            {
                _entityTitleLabel.Text = live.ChronicleName;
                _entityTitleLabel.SelfModulate = live switch
                {
                    Empire emp => emp.EmpireColor,
                    Star star => star.StarColor,
                    _ => new Color("00e5ff"),
                };
            }
            if (_entitySubtitleLabel != null)
                _entitySubtitleLabel.Text = subtitle;
        }
        else if (tombstone != null)
        {
            string typeUpper = string.IsNullOrEmpty(tombstone.EntityType)
                ? "ENTITY"
                : tombstone.EntityType.ToUpperInvariant();

            if (_badgeLabel != null)
                _badgeLabel.Text = $"CHRONICLE ARCHIVE  •  ARCHIVED {typeUpper}";
            if (_entityTitleLabel != null)
            {
                _entityTitleLabel.Text = tombstone.DisplayName;
                _entityTitleLabel.SelfModulate = new Color("ffb74d");
            }
            if (_entitySubtitleLabel != null)
            {
                string status = string.IsNullOrEmpty(tombstone.Status) ? "Archived" : tombstone.Status;
                _entitySubtitleLabel.Text = $"{status} ({TickManager.FormatDate(tombstone.LastKnownTick)})";
            }
        }
        else
        {
            if (_badgeLabel != null)
                _badgeLabel.Text = "CHRONICLE ARCHIVE";
            if (_entityTitleLabel != null)
            {
                _entityTitleLabel.Text = _currentTargetId;
                _entityTitleLabel.SelfModulate = new Color("8fa3bf");
            }
            if (_entitySubtitleLabel != null)
                _entitySubtitleLabel.Text = "No live entity or tombstone metadata available";
        }
    }

    private void OnTreeItemSelected()
    {
        TreeItem selected = _entityTree?.GetSelected();
        if (selected == null)
            return;

        string target = selected.GetMetadata(0).AsString();
        if (!string.IsNullOrEmpty(target))
        {
            NavigateToTarget(target, recordHistory: true);
        }
    }

    private void OnPriorityFilterPressed()
    {
        _viewMode = ChronicleFilter.NextViewMode(_viewMode);
        if (_priorityFilterButton != null)
            _priorityFilterButton.Text = ChronicleFilter.GetViewModeLabel(_viewMode);

        RefreshCurrentTarget(forceReload: true);
    }

    private void OnCategorySelected(long index)
    {
        if (index <= 0)
        {
            _selectedCategory = null;
        }
        else
        {
            var values = Enum.GetValues(typeof(EventCategory));
            int catIdx = (int)index - 1;
            _selectedCategory = (catIdx >= 0 && catIdx < values.Length)
                ? (EventCategory)values.GetValue(catIdx)
                : null;
        }

        RefreshCurrentTarget(forceReload: true);
    }

    private void OnTickUpdate(int tick)
    {
        if (!Visible || !GodotObject.IsInstanceValid(this) || IsQueuedForDeletion())
            return;

        RefreshCurrentTarget(forceReload: false);
    }

    public void CloseModal()
    {
        if (Instance == this)
            Instance = null;
        QueueFree();
    }

    private static long ComputeEmpirePopulation(Empire emp)
    {
        long total = 0;
        if (emp?.OwnedStars == null)
            return 0;
        foreach (var star in emp.OwnedStars)
        {
            if (star != null && GodotObject.IsInstanceValid(star))
                total += star.StarPopulation;
        }
        return total;
    }

    private static string NormalizeEntityId(string linkTarget)
    {
        if (string.IsNullOrWhiteSpace(linkTarget))
            return string.Empty;

        string trimmed = linkTarget.Trim();
        return trimmed.StartsWith("entity:", StringComparison.OrdinalIgnoreCase)
            ? trimmed.Substring("entity:".Length)
            : trimmed;
    }
}
