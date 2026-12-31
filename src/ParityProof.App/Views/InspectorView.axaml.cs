using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace ParityProof.App.Views;

public partial class InspectorView : UserControl
{
    public static readonly StyledProperty<ICommand?> CloseCommandProperty =
        AvaloniaProperty.Register<InspectorView, ICommand?>(nameof(CloseCommand));

    public InspectorView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Runs when the close button is pressed. Whoever hosts the view decides where it appears.
    /// </summary>
    public ICommand? CloseCommand
    {
        get => GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }
}
