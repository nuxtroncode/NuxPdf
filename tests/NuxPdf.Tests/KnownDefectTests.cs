using Xunit;
using Xunit.Sdk;

/// <summary>Tests for the <see cref="KnownDefect"/> wrapper itself.</summary>
public static class KnownDefectTests
{
    [Fact]
    public static void PassesWhileTheBodyFailsAnAssertion() =>
        KnownDefect.Expect("NUXPDF-0", "one equals two", () => Assert.Equal(1, 2));

    [Fact]
    public static void FailsAndNamesTheTicketOnceTheBodyPasses()
    {
        var failure = Assert.Throws<FailException>(() => KnownDefect.Expect("NUXPDF-0", "one equals one", () => Assert.Equal(1, 1)));
        Assert.Equal("NUXPDF-0 looks fixed: \"one equals one\" now holds. Remove the KnownDefect wrapper.", failure.Message);
    }

    [Fact]
    public static void LetsAnUnrelatedExceptionThrough()
    {
        // A missing asset, a typo or a crash is a broken test, not the defect.
        Assert.Throws<FileNotFoundException>(() => KnownDefect.Expect("NUXPDF-0", "never checked", () => throw new FileNotFoundException("asset")));
        Assert.Throws<NullReferenceException>(() => KnownDefect.Expect("NUXPDF-0", "never checked", () => throw new NullReferenceException()));
    }

    [Fact]
    public static void LetsTheProjectsOwnPlainAssertionsThrough()
    {
        // TestSupport.True and Equal throw a plain Exception, so they cannot stand in for the defect by accident.
        var thrown = Assert.Throws<Exception>(() => KnownDefect.Expect("NUXPDF-0", "never checked", () => TestSupport.True(false, "setup check")));
        Assert.Equal("setup check", thrown.Message);
    }

    [Fact]
    public static void WithAWrongExceptionPassesWhileTheBodyThrowsIt() =>
        KnownDefect.Expect<InvalidOperationException>("NUXPDF-0", "the call returns", () => throw new InvalidOperationException("crash"));

    [Fact]
    public static void WithAWrongExceptionAlsoPassesForAMoreSpecificException() =>
        KnownDefect.Expect<ArgumentException>("NUXPDF-0", "the call returns", () => throw new ArgumentOutOfRangeException("index"));

    [Fact]
    public static void CountsAFailureTheBodyRaisesItselfAsTheDefect() =>
        // Assert.Fail is an assertion like any other, so a body may use it to say "still wrong".
        KnownDefect.Expect("NUXPDF-0", "never holds", () => Assert.Fail("not yet"));

    [Fact]
    public static void WithAWrongExceptionStillPassesWhileTheBodyFailsAnAssertion() =>
        KnownDefect.Expect<InvalidOperationException>("NUXPDF-0", "one equals two", () => Assert.Equal(1, 2));

    [Fact]
    public static void WithAWrongExceptionFailsAndNamesTheTicketOnceTheBodyPasses()
    {
        var failure = Assert.Throws<FailException>(() => KnownDefect.Expect<InvalidOperationException>("NUXPDF-0", "the call returns", () => { }));
        Assert.Equal("NUXPDF-0 looks fixed: \"the call returns\" now holds. Remove the KnownDefect wrapper.", failure.Message);
    }

    [Fact]
    public static void WithAWrongExceptionLetsOtherExceptionsThrough() =>
        Assert.Throws<FileNotFoundException>(() => KnownDefect.Expect<InvalidOperationException>("NUXPDF-0", "never checked", () => throw new FileNotFoundException("asset")));
}
