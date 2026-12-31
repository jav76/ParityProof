using Avalonia;
using Avalonia.Controls.Primitives;
using ParityProof.Core.Enums;

namespace ParityProof.App.Controls;

/// <summary>
/// Shows the type of a file as an icon. Themes/Icons.axaml chooses it.
/// </summary>
public sealed class FileTypeIcon : TemplatedControl
{
    public static readonly StyledProperty<MediaCategory> CategoryProperty =
        AvaloniaProperty.Register<FileTypeIcon, MediaCategory>(nameof(Category));

    public MediaCategory Category
    {
        get => GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }
}
