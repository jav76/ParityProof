using System.Threading.Tasks;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Lets the user choose a folder. Tests pass one that answers at once.
/// </summary>
public interface IFolderPicker
{
    /// <summary>
    /// Returns the path of the chosen folder, or null when the user chose none.
    /// </summary>
    Task<string?> PickFolderAsync(string title);
}
