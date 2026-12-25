using Xunit;

/// <summary>
/// The documents of one long test, divided over several test classes that xUnit runs at the same time, so that the
/// test uses more than one core. Each class takes the next document that none has taken yet, until there are no more;
/// the classes together do every document once, and one class run by itself does all of them.
/// </summary>
/// <remarks>
/// The documents come out of one sequence of random numbers, so they are made one at a time and in their order, by
/// whichever class takes them. That makes them the documents one loop would make, however many classes there are.
/// They are not dealt out to the classes beforehand: one document takes forty seconds and the next a tenth of one.
/// No more documents are in memory at the same time than xUnit runs tests, which is one for each core, and
/// fewer where they would need too much of the machine's memory: see <see cref="DocumentMemory"/>.
/// </remarks>
/// <param name="count">How many documents there are.</param>
/// <param name="make">Makes the document with this number. Called for 0, 1, 2 and so on, never twice at the same time.</param>
/// <param name="check">Lays the document out and checks it. Called for several documents at the same time.</param>
/// <param name="checkTogether">
/// Checks what holds for all the documents together. Called once, by the class that finishes the last of them, with
/// the number that were checked; not called when one has failed.
/// </param>
/// <param name="memory">Says when there is memory for one more document; the one all these tests share by default.</param>
internal sealed class SharedDocuments<T>(int count, Func<int, T> make, Func<int, T, Task> check, Action<int> checkTogether, DocumentMemory? memory = null)
{
    private readonly DocumentMemory _memory = memory ?? DocumentMemory.Shared;
    private readonly Lock _gate = new();
    private int _next, _busy, _checked;
    private bool _failed;

    /// <summary>Takes documents and checks them until none is left: the whole of the test in each of the classes.</summary>
    public async Task Work()
    {
        while (true)
        {
            lock (_gate) if (_next >= count) return;
            await _memory.Enter(TestContext.Current.CancellationToken);
            try { if (!await Next()) return; }
            finally { _memory.Leave(); }
        }
    }

    /// <summary>Takes one document and checks it. False when there was none left.</summary>
    private async Task<bool> Next()
    {
        int number;
        T document;
        lock (_gate)
        {
            if (_next >= count) return false;
            number = _next++;
            // A failure that does not name its document, such as an exception of the library, is found by this line.
            TestContext.Current.TestOutputHelper?.WriteLine($"document {number}");
            try { document = make(number); }
            catch
            {
                // The random numbers are not where they should be for the next document, so there is none.
                _failed = true;
                _next = count;
                throw;
            }
            _busy++;
        }
        bool passed = false, last;
        try
        {
            await check(number, document);
            passed = true;
        }
        finally
        {
            lock (_gate)
            {
                _busy--;
                if (passed) _checked++; else _failed = true;
                last = _next >= count && _busy == 0 && !_failed;
            }
        }
        if (last) checkTogether(_checked);
        return true;
    }
}

/// <summary>
/// Lets one more random document start only while those in work leave memory for it. Most take little, but the layout
/// of the largest (176,000 pages) keeps 2.7 GB in use and that of another 2 GB, and side by side, with what the
/// collector has not collected yet, they took 6.5 GB: more than a machine with 8 GB has beside the Java that other
/// tests start. A document waits while more than a quarter of the machine's memory is in use and another one is in
/// work. So one always runs, and a machine with much memory for its cores never waits.
/// </summary>
/// <param name="limit">With more bytes than this in use, a document waits for the others.</param>
/// <param name="inUse">The bytes in use. Told whether to collect first, so that only what is really in use counts.</param>
internal sealed class DocumentMemory(long limit, Func<bool, long> inUse)
{
    /// <summary>The one for all the tests of this process, because they share its memory.</summary>
    public static DocumentMemory Shared { get; } = new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4, collect =>
    {
        if (collect) GC.Collect();
        return GC.GetGCMemoryInfo().HeapSizeBytes;
    });

    private readonly Lock _gate = new();
    private int _working, _left;

    /// <summary>Waits until there is memory for one more document. <see cref="Leave"/> has to follow.</summary>
    public async Task Enter(CancellationToken cancel)
    {
        for (int collectedAt = -1; ; await Task.Delay(100, cancel))
            lock (_gate)
            {
                // A collection stops every test, so there is one only when much is in use, and again when a document has ended.
                bool room = _working == 0 || inUse(false) <= limit;
                if (!room && collectedAt != _left)
                {
                    collectedAt = _left;
                    room = inUse(true) <= limit;
                }
                if (!room) continue;
                _working++;
                return;
            }
    }

    /// <summary>The document has ended.</summary>
    public void Leave()
    {
        lock (_gate)
        {
            _working--;
            _left++;
        }
    }
}

public static class SharedDocumentsTests
{
    // These tests are about something else than memory, and do not wait for the large documents of other tests.
    private static readonly DocumentMemory Plenty = new(long.MaxValue, _ => 0);

    private static Task Workers(int workers, Func<Task> work) => Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(work)));

    [Theory]
    [InlineData(120, 1)]
    [InlineData(120, 6)]
    [InlineData(15, 6)]
    [InlineData(2, 6)]
    public static async Task TogetherTheClassesDoEveryDocumentOnceAndMakeThemInOrder(int count, int classes)
    {
        // The documents are numbers of a sequence here: they are those of one loop only when they are made in order.
        var loop = new Random(424242);
        var expected = Enumerable.Range(0, count).Select(i => (i, loop.Next())).ToList();
        var random = new Random(424242);
        int making = 0;
        var made = new List<int>();
        var done = new List<(int, int)>();
        var together = new List<int>();
        var shared = new SharedDocuments<int>(count,
            i =>
            {
                Assert.Equal(1, Interlocked.Increment(ref making));   // one at a time
                Thread.Sleep(1);
                made.Add(i);
                Interlocked.Decrement(ref making);
                return random.Next();
            },
            async (i, document) => { await Task.Delay(i % 3); lock (done) done.Add((i, document)); },
            number => { lock (done) together.Add(done.Count == count ? number : -1); }, Plenty);
        await Workers(classes, shared.Work);
        Assert.Equal(Enumerable.Range(0, count), made);
        Assert.Equal(expected, done.Order());
        Assert.Equal([count], together);   // once, after the last document, with the number of them
        await shared.Work();               // a class that starts when all is done
        Assert.Equal(count, done.Count);
        Assert.Equal([count], together);
    }

    [Fact]
    public static async Task DocumentsAreCheckedAtTheSameTime()
    {
        // Each of the two waits for the other, so one after the other they would never end.
        using var both = new CountdownEvent(2);
        var cancel = TestContext.Current.CancellationToken;
        var shared = new SharedDocuments<int>(2, i => i,
            (_, _) => { both.Signal(); Assert.True(both.Wait(TimeSpan.FromMinutes(1), cancel)); return Task.CompletedTask; }, _ => { }, Plenty);
        await Workers(2, shared.Work);
    }

    [Fact]
    public static async Task ADocumentThatFailsFailsItsClassAndTheOthersAreStillDone()
    {
        int done = 0, together = 0;
        var shared = new SharedDocuments<int>(40, i => i,
            async (i, _) => { await Task.Yield(); Assert.True(i != 7, $"document {i}"); Interlocked.Increment(ref done); }, _ => together++, Plenty);
        var classes = Enumerable.Range(0, 4).Select(_ => Task.Run(shared.Work)).ToList();
        await Task.WhenAll(classes.Select(run => run.ContinueWith(_ => { }, TaskScheduler.Default)));
        var failed = Assert.Single(classes, run => run.IsFaulted);
        Assert.Contains("document 7", failed.Exception!.InnerException!.Message);
        Assert.Equal(39, done);
        Assert.Equal(0, together);
    }

    [Fact]
    public static async Task ADocumentThatCannotBeMadeFailsAndNoneIsMadeAfterIt()
    {
        int together = 0;
        var made = new List<int>();
        var shared = new SharedDocuments<int>(10, i => { made.Add(i); return i == 3 ? throw new InvalidOperationException("document 3") : i; },
            (_, _) => Task.CompletedTask, _ => together++, Plenty);
        Assert.Equal("document 3", (await Assert.ThrowsAsync<InvalidOperationException>(shared.Work)).Message);
        await shared.Work();
        Assert.Equal([0, 1, 2, 3], made);
        Assert.Equal(0, together);
    }

    [Fact]
    public static async Task WhatFailsForAllTogetherFailsTheClassThatFinishesThem()
    {
        var shared = new SharedDocuments<int>(3, i => i, (_, _) => Task.CompletedTask, _ => Assert.Fail("too long together"), Plenty);
        Assert.Contains("too long together", (await Assert.ThrowsAnyAsync<Exception>(shared.Work)).Message);
    }
}

public static class DocumentMemoryTests
{
    // A document that waits for ever fails its test after this many milliseconds.
    private const int Minute = 60_000;

    [Fact(Timeout = Minute)]
    public static async Task ADocumentWaitsWhileMuchIsInUseAndAnotherIsInWork()
    {
        var cancel = TestContext.Current.CancellationToken;
        var memory = new DocumentMemory(100, _ => 101);
        await memory.Enter(cancel);   // the first starts whatever is in use, or nothing ever would
        var second = memory.Enter(cancel);
        await Task.Delay(300, cancel);
        Assert.False(second.IsCompleted, "the second document waits");
        memory.Leave();
        await second;
    }

    [Fact]
    public static void ADocumentStartsBesideOthersWhereThereIsMemory()
    {
        var cancel = TestContext.Current.CancellationToken;
        int collections = 0;
        var memory = new DocumentMemory(100, collect => { if (collect) collections++; return 100; });
        for (int i = 0; i < 6; i++) Assert.True(memory.Enter(cancel).IsCompletedSuccessfully, $"document {i} starts at once");
        Assert.Equal(0, collections);
    }

    [Fact(Timeout = Minute)]
    public static async Task WhatIsOnlyNotCollectedYetDoesNotMakeADocumentWait()
    {
        var cancel = TestContext.Current.CancellationToken;
        int collections = 0;
        var memory = new DocumentMemory(100, collect => { if (collect) collections++; return collections > 0 ? 50 : 200; });
        await memory.Enter(cancel);
        Assert.Equal(0, collections);
        Assert.True(memory.Enter(cancel).IsCompletedSuccessfully);
        Assert.Equal(1, collections);
    }

    [Fact(Timeout = Minute)]
    public static async Task AWaitingDocumentCollectsAgainOnlyWhenAnotherHasEnded()
    {
        var cancel = TestContext.Current.CancellationToken;
        int collections = 0;
        long used = 0;
        var memory = new DocumentMemory(100, collect => { if (collect) Interlocked.Increment(ref collections); return Volatile.Read(ref used); });
        await memory.Enter(cancel);
        await memory.Enter(cancel);
        Volatile.Write(ref used, 200);
        var third = memory.Enter(cancel);
        await Task.Delay(500, cancel);
        Assert.Equal(1, Volatile.Read(ref collections));
        memory.Leave();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref collections) == 2, TimeSpan.FromMinutes(1)), "it looks again after one has ended");
        Assert.False(third.IsCompleted, "one is still in work and as much in use");
        memory.Leave();
        await third;
        Assert.Equal(2, Volatile.Read(ref collections));
    }

    [Fact(Timeout = Minute)]
    public static async Task ADocumentThatFailsOrCannotBeMadeGivesItsPlaceBack()
    {
        var cancel = TestContext.Current.CancellationToken;
        // With this much in use there is only one place, so a place that is kept would leave the next one waiting.
        var memory = new DocumentMemory(100, _ => 101);
        var fails = new SharedDocuments<int>(1, i => i, (_, _) => throw new InvalidOperationException("checked"), _ => { }, memory);
        await Assert.ThrowsAsync<InvalidOperationException>(fails.Work);
        var notMade = new SharedDocuments<int>(1, _ => throw new InvalidOperationException("made"), (_, _) => Task.CompletedTask, _ => { }, memory);
        await Assert.ThrowsAsync<InvalidOperationException>(notMade.Work);
        Assert.True(memory.Enter(cancel).IsCompletedSuccessfully);
    }

    [Fact(Timeout = Minute)]
    public static async Task WithMuchInUseTheDocumentsAreDoneOneAfterAnother()
    {
        var cancel = TestContext.Current.CancellationToken;
        int now = 0, most = 0, done = 0, together = 0;
        var shared = new SharedDocuments<int>(6, i => i, async (_, _) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref now));
            await Task.Delay(20, cancel);
            Interlocked.Decrement(ref now);
            Interlocked.Increment(ref done);
        }, _ => together++, new DocumentMemory(100, _ => 101));
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(shared.Work)));
        Assert.Equal((1, 6, 1), (most, done, together));
    }
}
