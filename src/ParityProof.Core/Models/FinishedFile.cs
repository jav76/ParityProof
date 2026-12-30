namespace ParityProof.Core.Models;

/// <param name="Index">
/// The position in <see cref="VerificationProgress.Files"/>, which is also the position in the final results.
/// </param>
/// <param name="Result">The final result for all backups, and the same object as in the final results.</param>
public readonly record struct FinishedFile(int Index, VerificationResultItem Result);
