namespace ParityProof.Core.Models;

/// <param name="Extension">In lower case with its dot, or empty for files without an extension.</param>
public sealed record SkippedFileType(string Extension, int FileCount)
{
    public string GetLabel() => Extension.Length == 0 ? "no extension" : Extension;
}
