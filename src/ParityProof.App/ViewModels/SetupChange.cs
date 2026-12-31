namespace ParityProof.App.ViewModels;

/// <summary>
/// Says that results may no longer describe the card and its backups.
/// </summary>
/// <param name="Reason">A clause without a final period, for the verdict: "Source path changed".</param>
/// <param name="Backup">The backup that came or went. Only with <see cref="SetupChangeKind.BackupConnection"/>.</param>
public sealed record SetupChange(string Reason, SetupChangeKind Kind, BackupDestinationViewModel? Backup = null);
