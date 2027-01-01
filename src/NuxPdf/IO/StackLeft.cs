using System.Runtime.CompilerServices;

namespace NuxPdf.IO;

/// <summary>
/// Whether the thread has stack left for what is inside one another in a file. A program whose stack is used up ends without an exception, and a thread can
/// have a stack that is smaller than what the levels take that NuxPdf reads.
/// </summary>
internal static class StackLeft
{
    /// <summary>Up to so many levels nothing is asked: files have no more, and those take little.</summary>
    public const int NotAskedUpTo = 16;

    /// <summary>Called for each level that is deeper than that.</summary>
    /// <exception cref="PdfFormatException">
    /// The thread has too little stack left. A refusal: how much is left says nothing of the file, so nothing is left out of the document because of it.
    /// </exception>
    public static void IsEnough()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw TooLittle();
    }

    private static PdfFormatException TooLittle() => PdfFormatException.Refusal(
        "The file has parts that are nested so deep that reading them needs more of the stack than the thread that NuxPdf runs on has left. Hardly any real file has that. If this one is sound, read it on a thread with a larger stack, such as new Thread(work, maxStackSize: 4 * 1024 * 1024).", null);
}
