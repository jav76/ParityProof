namespace ParityProof.App.ViewModels;

/// <summary>
/// One thing to do before the first check.
/// </summary>
/// <param name="Text">How to do it, or what was chosen once it is done.</param>
public sealed record SetupStep(int Number, string Title, string Text, bool IsDone);
