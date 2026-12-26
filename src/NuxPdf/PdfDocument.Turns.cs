namespace NuxPdf;

public sealed partial class PdfDocument
{
    // The thread whose call is changing the document now, by its managed number, or 0 for none.
    private int _changedBy;

    /// <summary>
    /// Taken by a call that changes the document, or reads what another call may be changing, for as long as the call
    /// runs. A call that comes from another thread meanwhile is refused before it does anything: two at once lose
    /// text, throw something that says nothing of the cause, or never return.
    /// </summary>
    /// <remarks>
    /// Nothing is kept between two calls, so it makes no difference which thread makes each: async code goes on
    /// on whatever thread it likes. No call may await while it has the turn. A call inside a call, on the
    /// same thread, has it already.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Another thread has the turn.</exception>
    internal Turn TakeTurn()
    {
        int me = Environment.CurrentManagedThreadId;
        // Only this thread writes its own number, so it cannot be read here unless a call further out wrote it.
        if (_changedBy == me) return default;
        if (Interlocked.CompareExchange(ref _changedBy, me, 0) != 0) throw InUse();
        return new Turn(this);
    }

    /// <summary>Refuses, where another thread has the turn, and takes none: for what is over at once.</summary>
    private void RequireNoOtherTurn()
    {
        int by = Volatile.Read(ref _changedBy);
        if (by != 0 && by != Environment.CurrentManagedThreadId) throw InUse();
    }

    private static InvalidOperationException InUse() =>
        new($"Another thread is using this {nameof(PdfDocument)} at this moment, so this call was refused and changed nothing. A document, with its pages and all else that belongs to it, is for one thread at a time: two that draw on it at once lose text. "
            + $"Draw the pages one after the other, without Parallel.ForEach or tasks that run side by side. Or make a document on each thread and, when all are done, put them together with {nameof(PdfDocument)}.{nameof(Merge)}. Fonts and images can be shared by all threads.");

    /// <summary>Gives the turn back when it is disposed of. The default one, of a call inside another, gives nothing back.</summary>
    internal readonly ref struct Turn(PdfDocument? document)
    {
        public void Dispose()
        {
            if (document is not null) Volatile.Write(ref document._changedBy, 0);
        }
    }
}
