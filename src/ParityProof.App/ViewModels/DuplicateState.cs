namespace ParityProof.App.ViewModels;

/// <summary>
/// What the Duplicates tab can truthfully say. Only <see cref="NoneFound"/> is an all-clear.
/// </summary>
public enum DuplicateState
{
    NotScanned,
    NoSourceMedia,
    NoneFound,
    HiddenByFilter,
    HasGroups
}
