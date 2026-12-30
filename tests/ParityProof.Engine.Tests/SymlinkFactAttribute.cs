namespace ParityProof.Engine.Tests;

// Runs only where the current account may create symbolic links.
public sealed class SymlinkFactAttribute : FactAttribute
{
    public SymlinkFactAttribute()
    {
        Skip = SymlinkSupport.SkipReason;
    }
}
