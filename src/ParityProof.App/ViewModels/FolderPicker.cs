using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Shows the folder dialog of the system above a window. In the Flatpak version this is the document portal, which can
/// return a path that must not be used: see <see cref="FolderRules"/>.
/// </summary>
internal sealed class FolderPicker(TopLevel owner) : IFolderPicker
{
    public async Task<string?> PickFolderAsync(string title)
    {
        FolderPickerOpenOptions options = new()
        {
            Title = title,
            AllowMultiple = false
        };
        IReadOnlyList<IStorageFolder> folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }
}
