namespace NuxPdf;

/// <summary>
/// How much of a QR code can be dirty, damaged or covered and still be read. More of it makes a code with more squares, which
/// are smaller at the same width.
/// </summary>
public enum QrErrorCorrection
{
    /// <summary>About 7% of the code. It has room for the longest texts: 2,953 bytes, or 7,089 digits.</summary>
    Low,
    /// <summary>About 15%, the default, and what the European and Swiss rules for payment codes ask for. It has room for 2,331 bytes.</summary>
    Medium,
    /// <summary>About 25%. It has room for 1,663 bytes.</summary>
    Quartile,
    /// <summary>About 30%, for labels that get dirty. It has room for 1,273 bytes.</summary>
    High,
}
