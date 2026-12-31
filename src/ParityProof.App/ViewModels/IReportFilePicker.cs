using System.Threading.Tasks;
using ParityProof.Core.Interfaces;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Lets the user choose where a report is saved. Tests pass one that answers at once.
/// </summary>
public interface IReportFilePicker
{
    /// <summary>
    /// Returns the path of the chosen file, or null when the user chose none.
    /// </summary>
    Task<string?> PickReportFileAsync(IReportGenerator generator);
}
