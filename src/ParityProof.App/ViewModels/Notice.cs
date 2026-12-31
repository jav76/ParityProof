using System.Windows.Input;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Something the app needs to tell the user besides the verdict and the running operation: a drive event, or how an
/// operation or export ended. A problem with the setup is shown next to its field instead: see
/// <see cref="SetupViewModel"/>.
/// </summary>
public sealed record Notice(
    NoticeSeverity Severity,
    string Message,
    string? ActionText = null,
    ICommand? Action = null)
{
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
