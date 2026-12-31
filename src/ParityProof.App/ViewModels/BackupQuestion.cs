using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Asks what to do about backups that an operation should use and cannot. Nothing has run yet.
/// </summary>
/// <param name="Backups">The backups that the question is about.</param>
/// <param name="TurnedOff">The IDs of the backups that are already turned off for this run.</param>
/// <param name="IsAboutARefusedCopy">The list of files to copy is gone, so the card is checked again instead.</param>
/// <param name="Start">Starts the operation again. Gets the IDs of all backups that are turned off for this run.</param>
public sealed record BackupQuestion(
    string Message,
    string Detail,
    bool CanTurnOff,
    bool IsAboutADifferentDrive,
    IReadOnlyList<BackupDestinationViewModel> Backups,
    IReadOnlyList<string> TurnedOff,
    bool IsAboutARefusedCopy,
    Func<IReadOnlyList<string>, Task> Start);
