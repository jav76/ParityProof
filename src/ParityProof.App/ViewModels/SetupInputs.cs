using System.Collections.Generic;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// What a check would use: a copy of the setup at one moment, which does not change with it.
/// </summary>
/// <param name="CardPath">Without spaces around it. Empty while no card is chosen.</param>
/// <param name="Backups">All backups, also the ones that are turned off, with names that tell them apart.</param>
public sealed record SetupInputs(
    string CardPath,
    IReadOnlyList<BackupDestination> Backups,
    VerificationMode Mode,
    FilterPreset FileFilter,
    bool ScansForDuplicates);
