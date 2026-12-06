using Godot;

/// <summary>
/// Shared helper for draggable and bottom-right corner-resizable inspector panels.
/// Ensures Background, ContentMargin, CloseButton, and ResizeGrip rescale cleanly
/// whenever the panel is resized.
/// </summary>
public sealed class PanelWindowHelper
{
    public static readonly Vector2 DefaultPanelSize = new Vector2(480f, 600f);
    public static readonly Vector2 MinPanelSize = new Vector2(360f, 420f);
    public const float ResizeGripSize = 22f;

    private bool _isDraggingWindow;
    private bool _isResizingWindow;
    private Vector2 _dragOffset = Vector2.Zero;
    private Vector2 _resizeStartMouse = Vector2.Zero;
    private Vector2 _resizeStartSize = Vector2.Zero;

    public bool IsDragging => _isDraggingWindow;
    public bool IsResizing => _isResizingWindow;

    public void Configure(Control panel)
    {
        if (panel == null || !GodotObject.IsInstanceValid(panel))
            return;

        panel.CustomMinimumSize = MinPanelSize;

        var background = panel.GetNodeOrNull<Control>("Background");
        if (background != null)
        {
            background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            background.Size = panel.Size;
        }

        var contentMargin = panel.GetNodeOrNull<Control>("Background/ContentMargin");
        if (contentMargin != null)
        {
            contentMargin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            contentMargin.Size = panel.Size;
        }

        var closeButton = panel.GetNodeOrNull<Control>("%CloseButton")
            ?? panel.GetNodeOrNull<Control>("CloseButton");
        if (closeButton != null && closeButton.AnchorLeft < 1f)
        {
            float buttonWidth = Mathf.Max(24f, closeButton.Size.X);
            float buttonHeight = Mathf.Max(24f, closeButton.Size.Y);
            closeButton.AnchorLeft = 1f;
            closeButton.AnchorRight = 1f;
            closeButton.AnchorTop = 0f;
            closeButton.AnchorBottom = 0f;
            closeButton.OffsetLeft = -(12f + buttonWidth);
            closeButton.OffsetRight = -12f;
            closeButton.OffsetTop = 10f;
            closeButton.OffsetBottom = 10f + buttonHeight;
        }

        if (panel.GetNodeOrNull<Control>("ResizeGrip") == null)
        {
            var grip = new Label
            {
                Name = "ResizeGrip",
                Text = "◢",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                AnchorLeft = 1f,
                AnchorRight = 1f,
                AnchorTop = 1f,
                AnchorBottom = 1f,
                OffsetLeft = -20f,
                OffsetRight = -6f,
                OffsetTop = -20f,
                OffsetBottom = -4f,
            };
            grip.AddThemeFontSizeOverride("font_size", 11);
            grip.AddThemeColorOverride("font_color", new Color(0f, 0.898f, 1f, 0.6f));
            panel.AddChild(grip);
        }
    }

    public static bool IsPointInResizeCorner(Control panel, Vector2 localPosition)
    {
        if (panel == null)
            return false;

        return localPosition.X >= panel.Size.X - ResizeGripSize
            && localPosition.Y >= panel.Size.Y - ResizeGripSize
            && localPosition.X <= panel.Size.X
            && localPosition.Y <= panel.Size.Y;
    }

    public static void ResizePanelTo(Control panel, Vector2 targetSize)
    {
        if (panel == null || !GodotObject.IsInstanceValid(panel))
            return;

        float minW = Mathf.Max(MinPanelSize.X, panel.CustomMinimumSize.X);
        float minH = Mathf.Max(MinPanelSize.Y, panel.CustomMinimumSize.Y);
        panel.Size = new Vector2(
            Mathf.Max(minW, targetSize.X),
            Mathf.Max(minH, targetSize.Y)
        );

        var background = panel.GetNodeOrNull<Control>("Background");
        if (background != null)
            background.Size = panel.Size;

        var contentMargin = panel.GetNodeOrNull<Control>("Background/ContentMargin");
        if (contentMargin != null)
            contentMargin.Size = panel.Size;
    }

    public void HandleInput(InputEvent @event)
    {
        if ((_isDraggingWindow || _isResizingWindow)
            && @event is InputEventMouseButton mb
            && mb.ButtonIndex == MouseButton.Left
            && !mb.Pressed)
        {
            _isDraggingWindow = false;
            _isResizingWindow = false;
        }
    }

    public void HandleGuiInput(Control panel, InputEvent @event, Control chronicleList = null)
    {
        if (panel == null || !GodotObject.IsInstanceValid(panel))
            return;

        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                if (IsPointInResizeCorner(panel, mb.Position))
                {
                    _isResizingWindow = true;
                    _isDraggingWindow = false;
                    _resizeStartMouse = mb.GlobalPosition;
                    _resizeStartSize = panel.Size;
                    panel.MouseDefaultCursorShape = Control.CursorShape.Fdiagsize;
                    return;
                }

                if (ChroniclePanelHelper.IsPointerOverChronicle(chronicleList))
                    return;

                _isDraggingWindow = true;
                _dragOffset = panel.GetGlobalMousePosition() - panel.GlobalPosition;
            }
            else
            {
                _isDraggingWindow = false;
                _isResizingWindow = false;
                panel.MouseDefaultCursorShape = IsPointInResizeCorner(panel, mb.Position)
                    ? Control.CursorShape.Fdiagsize
                    : Control.CursorShape.Arrow;
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            bool overCorner = IsPointInResizeCorner(panel, mm.Position);
            panel.MouseDefaultCursorShape = (overCorner || _isResizingWindow)
                ? Control.CursorShape.Fdiagsize
                : Control.CursorShape.Arrow;

            if (_isResizingWindow)
            {
                Vector2 nextSize = (mm.GlobalPosition != Vector2.Zero || _resizeStartMouse != Vector2.Zero)
                    ? _resizeStartSize + (mm.GlobalPosition - _resizeStartMouse)
                    : panel.Size + mm.Relative;
                ResizePanelTo(panel, nextSize);
            }
            else if (_isDraggingWindow)
            {
                panel.GlobalPosition = panel.GetGlobalMousePosition() - _dragOffset;
            }
        }
    }
}
