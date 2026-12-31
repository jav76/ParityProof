using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace ParityProof.App.Controls;

/// <summary>
/// The edge between a side panel and the rest of a <see cref="Grid"/>. Sets the width of the column with the panel, and
/// closes the column while it is hidden itself. Moves by mouse and with the arrow keys. A double click or Home resets it.
/// </summary>
public sealed class PanelSplitter : GridSplitter
{
    public static readonly StyledProperty<double> PanelWidthProperty =
        AvaloniaProperty.Register<PanelSplitter, double>(nameof(PanelWidth), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MinPanelWidthProperty =
        AvaloniaProperty.Register<PanelSplitter, double>(nameof(MinPanelWidth));

    public static readonly StyledProperty<double> MaxPanelWidthProperty =
        AvaloniaProperty.Register<PanelSplitter, double>(nameof(MaxPanelWidth), double.PositiveInfinity);

    private bool _isDragOver;

    public PanelSplitter()
    {
        ResizeDirection = GridResizeDirection.Columns;
        DoubleTapped += (_, _) => Reset();
    }

    public double PanelWidth
    {
        get => GetValue(PanelWidthProperty);
        set => SetValue(PanelWidthProperty, value);
    }

    /// <summary>
    /// The limits only apply when the user moves the edge. Another width that was set before stays as it is.
    /// </summary>
    public double MinPanelWidth
    {
        get => GetValue(MinPanelWidthProperty);
        set => SetValue(MinPanelWidthProperty, value);
    }

    public double MaxPanelWidth
    {
        get => GetValue(MaxPanelWidthProperty);
        set => SetValue(MaxPanelWidthProperty, value);
    }

    public double DefaultPanelWidth { get; set; }

    public int PanelColumn { get; set; }

    protected override Type StyleKeyOverride => typeof(GridSplitter);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateColumn();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PanelWidthProperty || change.Property == IsVisibleProperty)
        {
            UpdateColumn();
        }
    }

    protected override void OnDragStarted(VectorEventArgs e)
    {
        _isDragOver = false;
        base.OnDragStarted(e);
    }

    protected override void OnDragDelta(VectorEventArgs e)
    {
        if (_isDragOver)
        {
            return;
        }

        base.OnDragDelta(e);
        TakeWidthOfColumn();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Home)
        {
            Reset();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
        TakeWidthOfColumn();
    }

    // The base class takes a move back that is not finished. Here, the panel keeps the width it had last.
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        UpdateColumn();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new PanelSplitterAutomationPeer(this);

    private ColumnDefinition? FindColumn() => (Parent as Grid)?.ColumnDefinitions[PanelColumn];

    private void UpdateColumn() => FindColumn()?.Width = new GridLength(IsVisible ? PanelWidth : 0);

    // The base class only knows the column, not the limits.
    private void TakeWidthOfColumn()
    {
        if (FindColumn() is { } column && column.Width.Value != PanelWidth)
        {
            MovePanelTo(column.Width.Value);
            UpdateColumn();
        }
    }

    private void MovePanelTo(double width) =>
        SetCurrentValue(PanelWidthProperty, Math.Clamp(width, MinPanelWidth, MaxPanelWidth));

    // The second press of a double click has started a drag. The edge is away from the pointer now, so the smallest move
    // would bring the old width back.
    private void Reset()
    {
        _isDragOver = true;
        SetCurrentValue(PanelWidthProperty, DefaultPanelWidth);
    }

    private sealed class PanelSplitterAutomationPeer : ControlAutomationPeer, IRangeValueProvider
    {
        private readonly PanelSplitter _splitter;

        public PanelSplitterAutomationPeer(PanelSplitter splitter)
            : base(splitter)
        {
            _splitter = splitter;
            splitter.PropertyChanged += OnSplitterPropertyChanged;
        }

        public bool IsReadOnly => !_splitter.IsEffectivelyEnabled;

        public double Value => _splitter.PanelWidth;

        public double Minimum => _splitter.MinPanelWidth;

        // The width at the start of the app can be larger than what a move allows.
        public double Maximum => Math.Max(_splitter.MaxPanelWidth, _splitter.PanelWidth);

        public double SmallChange => _splitter.KeyboardIncrement;

        public double LargeChange => _splitter.KeyboardIncrement;

        public void SetValue(double value) => _splitter.MovePanelTo(value);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Separator;

        private void OnSplitterPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == PanelWidthProperty)
            {
                RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, e.OldValue, e.NewValue);
            }
        }
    }
}
