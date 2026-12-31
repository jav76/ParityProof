using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Controls;

/// <summary>
/// Shows a status as a mark with an optional label. Shape, color and wording come from Themes/StatusMark.axaml.
/// </summary>
public sealed class StatusMark : TemplatedControl
{
    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<StatusMark, StatusKind>(nameof(Status));

    public static readonly StyledProperty<bool> ShowLabelProperty =
        AvaloniaProperty.Register<StatusMark, bool>(nameof(ShowLabel), defaultValue: true);

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<StatusMark, double>(nameof(Size), defaultValue: 16);

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<StatusMark, string?>(nameof(Label));

    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public bool ShowLabel
    {
        get => GetValue(ShowLabelProperty);
        set => SetValue(ShowLabelProperty, value);
    }

    /// <summary>
    /// The height of the mark. Its width follows.
    /// </summary>
    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>
    /// The wording for the status. The theme sets it unless the view gives its own, such as "Match" for a checksum. Screen readers announce it even when the label is hidden.
    /// </summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StatusMarkAutomationPeer(this);

    private sealed class StatusMarkAutomationPeer(StatusMark owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string? GetNameCore() => AutomationProperties.GetName(owner) ?? owner.Label;

        // Without this, screen readers would announce a visible label twice.
        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
