using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// The long names that were read while one list of fields is gone through: any number of fields can have one text as their
/// name. A short one is read again about as fast as it is looked up, and each file of a merge goes through all fields that the target has.
/// Made anew for each list, as a name can be changed in its own bytes at any time.
/// </summary>
internal struct LongNames
{
    private HashSet<PdfString>? _read;

    /// <summary>How many it keeps.</summary>
    public readonly int Count => _read?.Count ?? 0;

    /// <summary>Whether a name is to be read: one that is short, or was not met before.</summary>
    public bool IsNew(PdfString name)
    {
        if (name.Bytes.Length <= 100) return true;
        return (_read ??= new(ReferenceEqualityComparer.Instance)).Add(name);
    }
}
