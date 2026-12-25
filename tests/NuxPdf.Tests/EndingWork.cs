using System.Diagnostics;
using Xunit;
using static TestSupport;

/// <summary>
/// Ends a test whose work never ends, without failing one that a busy machine only makes slow. What is counted is the
/// processor time of the thread that does the work, which other programs do not lengthen as they do the time on the
/// wall. The clock on the wall only ends work that waits and uses no processor, after a long time.
/// </summary>
internal static class EndingWork
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Runs work that stays on one thread, and fails when it has used up its processor time or its wait.</summary>
    /// <param name="work">The work. It runs on a background thread of its own, which is left to itself when given up on.</param>
    /// <param name="what">What the failure names.</param>
    /// <param name="processor">How much processor time the thread may use.</param>
    /// <param name="wait">How long to wait on the wall clock; 15 minutes by default.</param>
    public static async Task<T> Run<T>(Func<T> work, string what, TimeSpan processor, TimeSpan? wait = null)
    {
        var cancel = TestContext.Current.CancellationToken;
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id = 0;
        new Thread(() =>
        {
            Volatile.Write(ref id, NativeId());
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = what }.Start();
        var waited = Stopwatch.StartNew();
        while (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromMilliseconds(500), cancel)) != done.Task)
        {
            cancel.ThrowIfCancellationRequested();
            var used = ProcessorTime(Volatile.Read(ref id));
            True(used is null || used < processor, $"{what} did not finish: it used {used?.TotalSeconds:F0} s of processor time");
            True(waited.Elapsed < (wait ?? TimeSpan.FromMinutes(15)), $"{what} did not finish in {waited.Elapsed.TotalSeconds:F0} s");
        }
        return await done.Task;
    }

    // The number the system gives the calling thread; 0 where there is no way to ask, and then only the wait counts.
    private static int NativeId()
    {
        if (OperatingSystem.IsWindows()) return (int)GetCurrentThreadId();
        // On Linux a link that reads "<process>/task/<thread>".
        return OperatingSystem.IsLinux() && new DirectoryInfo("/proc/thread-self").LinkTarget is { } link ? int.Parse(Path.GetFileName(link)) : 0;
    }

    private static TimeSpan? ProcessorTime(int thread)
    {
        using var process = Process.GetCurrentProcess();
        try { return process.Threads.Cast<ProcessThread>().FirstOrDefault(one => one.Id == thread)?.TotalProcessorTime; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException or IOException) { return null; }   // it has just ended
    }
}

public static class EndingWorkTests
{
    [Fact]
    public static async Task WorkThatEndsGivesWhatItMade() =>
        Assert.Equal(42, await EndingWork.Run(() => 42, "the work", TimeSpan.FromMinutes(1)));

    [Fact]
    public static async Task WhatTheWorkThrowsIsThrown() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => EndingWork.Run<int>(() => throw new InvalidOperationException(), "the work", TimeSpan.FromMinutes(1)));

    [Fact]
    public static async Task WorkThatWaitsLongerThanItsProcessorTimeIsNotGivenUpOn() =>
        Assert.Equal(1, await EndingWork.Run(() => { Thread.Sleep(2500); return 1; }, "the work", TimeSpan.FromSeconds(1)));

    [Theory]
    [InlineData(true, "of processor time")]
    [InlineData(false, "did not finish in")]
    public static async Task WorkThatNeverEndsFailsTheTest(bool busy, string says)
    {
        // It goes round, or waits, until the test has its failure; then it is let go, so that it costs the run no more.
        using var stop = new ManualResetEventSlim();
        try
        {
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => EndingWork.Run(
                () => { while (busy && !stop.IsSet) { } stop.Wait(); return 0; }, "the loop",
                processor: TimeSpan.FromSeconds(busy ? 1 : 60), wait: busy ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(1)));
            Assert.Contains(says, failure.Message);
        }
        finally { stop.Set(); }
    }
}
