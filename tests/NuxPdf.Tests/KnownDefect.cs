using Xunit;
using Xunit.Sdk;

/// <summary>
/// A test for a defect that is not fixed yet. The body asserts the CORRECT behaviour.
/// While the defect exists the body fails and this passes. Once the body passes this fails,
/// telling whoever fixed it to remove the wrapper so the test becomes a normal one.
/// </summary>
/// <remarks>
/// Mark such a test with <c>[Trait("KnownDefect", "NUXPDF-nn")]</c> so the open defects can be listed.
/// Build and load documents outside the wrapper: an exception that is not the defect must fail the test.
/// </remarks>
public static class KnownDefect
{
    /// <summary>
    /// For a defect that shows as a wrong result. Only a failed xUnit assertion counts as "the defect is
    /// still there"; any other exception leaves the body, so a missing asset or a typo is not mistaken for it.
    /// </summary>
    /// <param name="ticket">The ticket that fixes the defect, such as "NUXPDF-21".</param>
    /// <param name="summary">The correct behaviour in a few words; it completes "... now holds".</param>
    /// <param name="correctBehaviour">Assertions that pass once the defect is fixed.</param>
    public static void Expect(string ticket, string summary, Action correctBehaviour)
    {
        try { correctBehaviour(); }
        catch (XunitException stillFailing) { Report(ticket, summary, stillFailing); return; }
        LooksFixed(ticket, summary);
    }

    /// <summary>
    /// For a defect that shows as the wrong exception or a crash: <typeparamref name="TWrongException"/>
    /// thrown by the body also counts as "the defect is still there".
    /// </summary>
    public static void Expect<TWrongException>(string ticket, string summary, Action correctBehaviour) where TWrongException : Exception
    {
        try { correctBehaviour(); }
        catch (XunitException stillFailing) { Report(ticket, summary, stillFailing); return; }
        catch (TWrongException stillThrown) { Report(ticket, summary, stillThrown); return; }
        LooksFixed(ticket, summary);
    }

    // Kept in the test's output so that a known failure is reported with its reason, not hidden.
    private static void Report(string ticket, string summary, Exception observed) =>
        TestContext.Current.TestOutputHelper?.WriteLine($"Known defect {ticket}: \"{summary}\" does not hold yet. {observed.GetType().Name}: {observed.Message}");

    private static void LooksFixed(string ticket, string summary) =>
        Assert.Fail($"{ticket} looks fixed: \"{summary}\" now holds. Remove the KnownDefect wrapper.");
}
