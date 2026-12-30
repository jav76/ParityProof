namespace ParityProof.Engine.Tests;

// Runs only where the current account may create symbolic links.
public sealed class SymlinkTheoryAttribute : TheoryAttribute
{
    public SymlinkTheoryAttribute()
    {
        Skip = SymlinkSupport.SkipReason;
    }
}
