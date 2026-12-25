using System.Diagnostics;

/// <summary>
/// The processor time the calling thread has used, which a busy machine does not lengthen as it does the wall-clock
/// time. For work that stays on one thread. Falls back to the wall clock where the system gives no such time.
/// </summary>
internal static class ThreadCpu
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ClockGetTime(int clock, out TimeSpec time);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    /// <summary>The seconds of processor time the calling thread has used so far; to be subtracted from another reading.</summary>
    public static double Seconds()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user) ? (kernel + user) / 1e7 : Wall();
            if (OperatingSystem.IsLinux() && ClockGetTime(3, out var time) == 0) // CLOCK_THREAD_CPUTIME_ID
                return time.Seconds + time.Nanoseconds / 1e9;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return Wall();
    }

    /// <summary>What a piece of work costs the calling thread: its processor time, and the bytes it allocates.</summary>
    public static (double Seconds, long Bytes) Cost(Action work)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = Seconds();
        work();
        return (Seconds() - started, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>
    /// What the calling thread has used of its processor so far, in a unit that is the system's own: only the ratio of
    /// two differences says anything, and it does for work of any length. Windows counts the time of a thread in steps
    /// of a sixty-fourth of a second (<see cref="Seconds"/>), and beside it the cycles exactly, which are taken here.
    /// Linux gives a program no cycles unless its administrator allows it, and does not have to: its time of a thread is
    /// kept in nanoseconds.
    /// </summary>
    public static double Used()
    {
        try
        {
            if (OperatingSystem.IsWindows() && QueryThreadCycleTime(GetCurrentThread(), out ulong cycles)) return cycles;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return Seconds();
    }

    /// <summary>
    /// How many times as much processor as <paramref name="before"/> a piece of work costs that does nearly the same.
    /// </summary>
    /// <remarks>
    /// Two measurements some time apart differ by a tenth and more on a busy machine: what else runs on the core and in
    /// its caches changes, and so does the speed of its clock. So the two are measured turn about, a few milliseconds
    /// each, and each pair gives a ratio of its own, in which both had the same machine. Which goes first changes with
    /// every pair. The median of the ratios is taken: what falls on one side of a pair (a collection of memory, another
    /// program let in) puts that pair far off, on either side, and does not move the median. The work is run first until
    /// its code is compiled for good.
    /// </remarks>
    /// <param name="pairs">How many pairs are measured.</param>
    /// <param name="seconds">How long one side of a pair should take: the work is repeated for it.</param>
    /// <param name="most">After this many seconds of the clock on the wall no more pairs are begun, once there are eleven.</param>
    public static double Ratio(Action work, Action before, int pairs = 41, double seconds = 0.003, double most = 4)
    {
        for (int round = 0; round < 3; round++)
        {
            double started = Wall();
            for (int i = 0; i < 35 && (i < 4 || Wall() - started < 0.2); i++)
            {
                work();
                before();
            }
            Thread.Sleep(120); // (The runtime compiles code that is used much a tenth of a second later, beside the program.)
        }
        int times = Times(before, seconds, Wall);
        var ratios = new List<double>();
        double begun = Wall();
        for (int i = 0; i < pairs && (i < 11 || Wall() - begun < most); i++)
        {
            double first = Of(i % 2 == 0 ? work : before), second = Of(i % 2 == 0 ? before : work);
            ratios.Add(i % 2 == 0 ? first / second : second / first);
        }
        ratios.Sort();
        return ratios[ratios.Count / 2];

        double Of(Action some)
        {
            double started = Used();
            for (int i = 0; i < times; i++) some();
            return Used() - started;
        }
    }

    /// <summary>How often work is to be repeated for it to take this long by a clock: at least once, at most a thousand times.</summary>
    /// <remarks>
    /// It is run once, twice, four times and so on until the clock shows that long, and the least time of three such
    /// runs counts. So the clock may be a coarse one: until its first step the work is only run twice as often again. To
    /// divide by the time of one run made a thousand times of everything where the clock stood still for that run, as
    /// the time of a thread does on Windows for a sixty-fourth of a second.
    /// </remarks>
    internal static int Times(Action work, double seconds, Func<double> clock)
    {
        for (int times = 1; times < 1_000; times *= 2)
        {
            double took = double.MaxValue;
            for (int run = 0; run < 3 && took >= seconds; run++)
            {
                double started = clock();
                for (int i = 0; i < times; i++) work();
                took = Math.Min(took, clock() - started);
            }
            if (took >= seconds) return Math.Max(1, (int)(times * seconds / took));
        }
        return 1_000;
    }

    private static double Wall() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
