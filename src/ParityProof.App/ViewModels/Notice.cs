using System.Windows.Input;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Something the app needs to tell the user besides the verdict and the running operation: a missing input, a drive
/// event, or how an operation or export ended.
/// </summary>
public sealed record Notice(
    NoticeSeverity Severity,
    string Message,
    string? ActionText = null,
    ICommand? Action = null)
{
    /// <summary>
    /// Asks the user to correct the card, the backups or the settings, so it no longer applies once one of them changes.
    /// </summary>
    public bool IsInputProblem { get; init; }

    public string SeverityText => Severity switch
    {
        NoticeSeverity.Error => "ERROR",
        NoticeSeverity.Warning => "WARNING",
        _ => "NOTE"
    };

    public bool IsWarning => Severity == NoticeSeverity.Warning;

    public bool IsError => Severity == NoticeSeverity.Error;

    public bool HasAction => Action is not null;
}
