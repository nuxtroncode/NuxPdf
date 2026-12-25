using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A font collection is made once and used by every thread of an application: fonts are registered and asked
/// for at the same time, and a font is loaded by whichever thread uses it first. These tests share the
/// helpers of <see cref="ConcurrencyTests"/>; the font files are made by <see cref="TestFonts"/>.
/// </summary>
public static partial class ConcurrencyTests
{
    [Fact]
    public static void FontsAreRegisteredAndAskedForAtTheSameTime()
    {
        // Twenty-four families of one font each, as files in a folder and as bytes.
        const int families = 24;
        using var folder = new TestFonts.Folder();
        byte[] original = TestFonts.BuiltIn("Cousine-Regular");
        string[] names = Enumerable.Range(0, families).Select(i => $"Crowd {i:00}").ToArray();
        string[] files = Enumerable.Range(0, families).Select(i => $"Crowd{i:00}.ttf").ToArray();
        byte[][] bytes = names.Select(name => TestFonts.Renamed(original, name, "Regular")).ToArray();
        for (int i = 0; i < families; i++) File.WriteAllBytes(folder.PathOf(files[i]), bytes[i]);
        double width = new PdfFont(PdfFontFamily.Cousine.Regular, 10).MeasureWidth("Crowd");

        for (int round = 0; round < 4; round++)
        {
            var fonts = new PdfFontCollection();
            // A quarter of the threads register the folder, a quarter the files one by one, a quarter the bytes,
            // each in an order of its own, and all of them ask for every family while that goes on. So the same
            // font arrives from several places at once, and is asked for before, while and after it arrives.
            var seen = Together(Threads, thread =>
            {
                var mine = new PdfFontFace?[families];
                int found = 0;
                void Ask()
                {
                    for (int i = 0; i < families; i++)
                    {
                        if (mine[i] is not null) continue;
                        if (fonts.TryGetFamily(names[i], out var family))
                        {
                            mine[i] = family.Regular;
                            found++;
                        }
                        // Not there yet: asking for it fails as it does for any name that is not registered,
                        // unless it has arrived since.
                        else if (Record.Exception(() => fonts.GetFace(names[i])) is { } thrown and not PdfFontNotFoundException)
                            throw new Exception($"Asking for \"{names[i]}\" before it was registered threw {thrown.GetType().Name}: {thrown.Message}");
                    }
                    if (!ReferenceEquals(PdfFontFamily.Tinos, fonts.GetFamily("Tinos"))) throw new Exception("A built-in family was not the built-in family.");
                    if (fonts.FamilyNames.Count < 6 || fonts.SkippedFiles.Count != 0) throw new Exception("The lists of the collection are wrong while fonts are registered.");
                }

                for (int step = 0; step < families; step++)
                {
                    int i = (step * 7 + thread * 5) % families;   // 7 and 24 have no common factor: every font once
                    switch (thread % 4)
                    {
                        case 0: if (step == thread) fonts.AddFolder(folder.Path); break;
                        case 1: fonts.AddFile(folder.PathOf(files[i])); break;
                        case 2: fonts.AddBytes(bytes[i]); break;
                    }
                    Ask();
                }
                var limit = DateTime.UtcNow.AddMinutes(2);
                while (found < families)
                {
                    if (DateTime.UtcNow > limit) throw new Exception($"Only {found} of {families} families were found within two minutes.");
                    Ask();
                    Thread.Yield();
                }
                return mine;
            });

            Equal(families + 6, fonts.FamilyNames.Count, "families in the collection");
            for (int i = 0; i < families; i++)
            {
                var family = fonts.GetFamily(names[i]);
                Equal($"Crowd{i:00}-Regular", family.Regular.Name);
                Near(width, new PdfFont(family.Regular, 10).MeasureWidth("Crowd"), "the font measures as the file it was made from");
                // However often and from wherever the font was registered, it is one face, and every thread has it.
                for (int thread = 0; thread < Threads; thread++)
                    True(ReferenceEquals(family.Regular, seen[thread][i]), $"Round {round}: thread {thread} got another face of \"{names[i]}\" than the collection gives now.");
            }
        }
    }

    [Fact]
    public static void ThreadsThatAskTogetherForAFaceThatIsNotLoadedYetGetOneFace()
    {
        // Faces that nothing has asked for yet, so the threads race to load each of them. Half are registered as
        // files, which are read when the face is first used, half as bytes. The threads take the faces in the
        // same order and wait for one another before each, so that they ask together.
        const int faces = 48;
        using var folder = new TestFonts.Folder();
        byte[] original = TestFonts.BuiltIn("Cousine-Regular");
        string[] names = Enumerable.Range(0, faces).Select(i => $"Race {i:00}").ToArray();
        var fonts = new PdfFontCollection();
        for (int i = 0; i < faces; i++)
        {
            byte[] font = TestFonts.Renamed(original, names[i], "Regular");
            if (i % 2 == 1) fonts.AddBytes(font);
            else
            {
                File.WriteAllBytes(folder.PathOf($"Race{i:00}.ttf"), font);
                fonts.AddFile(folder.PathOf($"Race{i:00}.ttf"));
            }
        }

        var waiting = new int[faces];
        var got = Together(Threads, thread =>
        {
            var mine = new (PdfFontFamily Family, PdfFontFace Face)[faces];
            for (int i = 0; i < faces; i++)
            {
                Interlocked.Increment(ref waiting[i]);
                var spin = new SpinWait();
                while (Volatile.Read(ref waiting[i]) < Threads) spin.SpinOnce(sleep1Threshold: -1);
                // The three ways to a face: through the family, by name and style, and as a font at a size.
                var family = fonts.GetFamily(names[i]);
                mine[i] = (family, (thread % 3) switch { 0 => family.Regular, 1 => fonts.GetFace(names[i]), _ => fonts.GetFont(names[i], 10).Face });
            }
            return mine;
        });

        for (int i = 0; i < faces; i++)
        {
            Equal($"Race{i:00}-Regular", got[0][i].Face.Name);
            for (int thread = 1; thread < Threads; thread++)
            {
                True(ReferenceEquals(got[0][i].Family, got[thread][i].Family), $"Face {i}: thread {thread} got another family object than thread 0.");
                True(ReferenceEquals(got[0][i].Face, got[thread][i].Face), $"Face {i}: thread {thread} got another face than thread 0, so the font was loaded twice.");
            }
            True(ReferenceEquals(got[0][i].Face, fonts.GetFace(names[i])), $"face {i}: asking later gives the face the threads got");
        }
    }

    /// <summary>
    /// How often a thread gets a family of the collection by name within the given time. The names are asked
    /// for in turn, each as a document asks for it: by <see cref="PdfFontCollection.GetFamily"/>.
    /// </summary>
    private static long LookupsWithin(PdfFontCollection fonts, string[] names, TimeSpan time)
    {
        long lookups = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed < time)
        {
            for (int i = 0; i < 64; i++)
                if (fonts.GetFamily(names[(int)(lookups++ % names.Length)]) is null) throw new Exception("A family was not found.");
        }
        return lookups;
    }

    /// <summary>
    /// A collection of many small fonts, each a family of its own, and the names of the families.
    /// </summary>
    private static (PdfFontCollection Fonts, string[] Names) ManyFamilies(int families)
    {
        byte[] font = TestFonts.Small();
        string[] names = Enumerable.Range(0, families).Select(i => $"Stall {i:0000}").ToArray();
        var fonts = new PdfFontCollection();
        foreach (string name in names) fonts.AddBytes(TestFonts.Renamed(font, name, "Regular"));
        return (fonts, names);
    }

    /// <summary>
    /// Threads that do nothing but ask a collection for a name that is not registered, until they are stopped.
    /// They can be told to rest and to go on, so that what another thread gets done can be measured with them
    /// and without them in turn.
    /// </summary>
    private sealed class ThreadsThatKeepMissing : IDisposable
    {
        private const int Working = 0, Resting = 1, Stopped = 2;
        private readonly Thread[] _threads;
        private int _state = Resting, _atRest;
        private long _misses;
        private Exception? _failure;

        public ThreadsThatKeepMissing(PdfFontCollection fonts, int threads)
        {
            _threads = new Thread[threads];
            for (int t = 0; t < threads; t++)
            {
                // A name that is close to many of the registered ones, as a misspelt name in a settings file is,
                // so that the search for the closest name has work to do.
                string name = $"Stal {t:0000} Bold";
                _threads[t] = new Thread(() =>
                {
                    while (true)
                    {
                        int state = Volatile.Read(ref _state);
                        if (state == Stopped) return;
                        if (state == Resting)
                        {
                            Interlocked.Increment(ref _atRest);
                            while (Volatile.Read(ref _state) == Resting) Thread.Sleep(1);
                            Interlocked.Decrement(ref _atRest);
                            continue;
                        }
                        try
                        {
                            fonts.GetFamily(name);
                            Volatile.Write(ref _failure, new Exception($"\"{name}\" is not registered, and was found."));
                            return;
                        }
                        catch (PdfFontNotFoundException) { Interlocked.Increment(ref _misses); }
                        catch (Exception e) { Volatile.Write(ref _failure, e); return; }
                    }
                })
                { IsBackground = true, Name = "ConcurrencyTests missing " + t };
                _threads[t].Start();
            }
        }

        /// <summary>How often the threads were told so far that the name is not registered.</summary>
        public long Misses => Interlocked.Read(ref _misses);

        private void Until(Func<bool> reached, string what)
        {
            var limit = DateTime.UtcNow.AddMinutes(2);
            while (!reached())
            {
                if (Volatile.Read(ref _failure) is { } thrown) throw new Exception("A thread that asked for a name that is not registered failed: " + thrown.Message, thrown);
                if (DateTime.UtcNow > limit) throw new Exception($"Within two minutes, the threads that ask for a name that is not registered {what}.");
                Thread.Sleep(1);
            }
        }

        /// <summary>Returns when every thread has stopped asking.</summary>
        public void Rest()
        {
            Volatile.Write(ref _state, Resting);
            Until(() => Volatile.Read(ref _atRest) == _threads.Length, "did not come to rest");
        }

        /// <summary>Returns when the threads are asking again, and have been told as many times as there are threads.</summary>
        public void Work()
        {
            long before = Misses;
            Volatile.Write(ref _state, Working);
            Until(() => Volatile.Read(ref _atRest) == 0 && Misses >= before + _threads.Length, "did not get to work");
        }

        public void Dispose()
        {
            Volatile.Write(ref _state, Stopped);
            foreach (var thread in _threads) thread.Join(TimeSpan.FromMinutes(2));
            if (Volatile.Read(ref _failure) is { } thrown) throw new Exception("A thread that asked for a name that is not registered failed: " + thrown.Message, thrown);
        }
    }

    [Fact]
    public static void ThreadsThatAskForANameThatIsNotThereDoNotHoldUpTheOthers()
    {
        // The error for a name that is not registered takes long to write in a collection of many families: it
        // looks through every name for the closest. While threads do nothing but ask for such a name, another
        // thread asks for names that are there. Nothing it needs is held by the others, so it gets on about as
        // fast as it does alone; were the error written while a lock of the collection is held, it would get a
        // turn a few hundred times a second.
        var (fonts, names) = ManyFamilies(600);
        var window = TimeSpan.FromMilliseconds(150);
        LookupsWithin(fonts, names, window);   // the first run makes the family objects

        long alone = 0, beside = 0, misses;
        using (var missing = new ThreadsThatKeepMissing(fonts, 3))
        {
            // With them and without them in turn, and the best of each: other tests run beside this one and take
            // the processors away for a while, which then happens to both.
            for (int round = 0; round < 6; round++)
            {
                missing.Rest();
                alone = Math.Max(alone, LookupsWithin(fonts, names, window));
                missing.Work();
                beside = Math.Max(beside, LookupsWithin(fonts, names, window));
            }
            misses = missing.Misses;
        }

        string measured = $"In {window.TotalMilliseconds:F0} ms a thread got {alone:N0} families by name alone, and {beside:N0} beside three threads that " +
            $"kept asking for a name that is not registered ({misses:N0} times in all).";
        True(misses >= 18, "sanity: the other threads were at work. " + measured);
        // The three threads take processors too, so "as fast" is not to be had on a small machine. A lock around
        // the error makes it thousands of times slower; a twenty-fifth of the speed is far from both.
        InTime(beside * 25 >= alone, measured + " Asking for a name that is not registered holds up the threads that ask for one that is.");
    }

    /// <summary>
    /// How often a thread registers a font within the given time: first a font that the collection has not
    /// seen, so that what the collection holds is made anew, and then one that it has, again and again. Every
    /// call waits its turn among the registrations.
    /// </summary>
    private static long RegistrationsWithin(PdfFontCollection fonts, byte[] unseen, byte[] seen, TimeSpan time)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        fonts.AddBytes(unseen);
        long registrations = 1;
        while (watch.Elapsed < time)
        {
            for (int i = 0; i < 8; i++) fonts.AddBytes(seen);
            registrations += 8;
        }
        return registrations;
    }

    [Fact]
    public static void ThreadsThatAskForANameThatIsNotThereDoNotHoldUpAThreadThatRegisters()
    {
        // As the test above, for a thread that registers fonts while three others do nothing but ask for a name
        // that is not registered. Registering waits for other registrations and for nothing else: were the
        // error for a name written while the lock of the registrations is held, a registration would get its
        // turn a few times a second.
        var (fonts, _) = ManyFamilies(600);
        byte[] small = TestFonts.Small(), seen = TestFonts.Renamed(small, "Arrival", "Regular");
        const int rounds = 6;
        byte[][] unseen = Enumerable.Range(0, 1 + 2 * rounds).Select(i => TestFonts.Renamed(small, $"Arrival {i:00}", "Regular")).ToArray();
        var window = TimeSpan.FromMilliseconds(150);
        fonts.AddBytes(seen);
        RegistrationsWithin(fonts, unseen[0], seen, window);   // the first run is not measured

        long alone = 0, beside = 0, misses;
        using (var missing = new ThreadsThatKeepMissing(fonts, 3))
        {
            for (int round = 0; round < rounds; round++)
            {
                missing.Rest();
                alone = Math.Max(alone, RegistrationsWithin(fonts, unseen[1 + 2 * round], seen, window));
                missing.Work();
                beside = Math.Max(beside, RegistrationsWithin(fonts, unseen[2 + 2 * round], seen, window));
            }
            misses = missing.Misses;
        }

        string measured = $"In {window.TotalMilliseconds:F0} ms a thread registered {alone:N0} fonts alone, and {beside:N0} beside three threads that " +
            $"kept asking for a name that is not registered ({misses:N0} times in all).";
        True(misses >= 18, "sanity: the other threads were at work. " + measured);
        // Every font that was registered meanwhile is there.
        Equal(600 + 6 + 1 + unseen.Length, fonts.FamilyNames.Count, "families in the collection");
        for (int i = 0; i < unseen.Length; i++) Equal($"Arrival{i:00}-Regular", fonts.GetFace($"Arrival {i:00}").Name);
        InTime(beside * 25 >= alone, measured + " Asking for a name that is not registered holds up a thread that registers fonts.");
    }

    /// <summary>
    /// Runs <paramref name="throws"/> on a thread, and stops that thread at the very point where it throws a
    /// <typeparamref name="TException"/>: the runtime tells of every exception there, on the thread that throws
    /// it, before anything that the thread holds is let go of. While it stands there, <paramref name="beside"/>
    /// runs on another thread, and says what it is doing as it goes. Gives what it was doing when it had to
    /// wait for the stopped thread, or null when it came to its end without waiting (ten seconds for what
    /// takes a millisecond: a thread that waits for the stopped one never comes back), then what it threw, and
    /// what the stopped thread threw in the end.
    /// </summary>
    private static (string? Waited, Exception? BesideThrew, Exception? StoppedThrew) BesideAThreadStoppedAtItsThrow<TException>(Action throws, Action<Action<string>> beside)
        where TException : Exception
    {
        using var atTheThrow = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        Thread? stopped = null;
        Exception? stoppedThrew = null, besideThrew = null;
        string doing = "a thread";
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> told = (_, thrown) =>
        {
            // Every exception of every test that runs beside this one comes by here: only the one thread is stopped, once.
            if (thrown.Exception is not TException || !ReferenceEquals(Thread.CurrentThread, Volatile.Read(ref stopped)) || atTheThrow.IsSet) return;
            atTheThrow.Set();
            goOn.Wait(TimeSpan.FromMinutes(2));
        };
        AppDomain.CurrentDomain.FirstChanceException += told;
        try
        {
            var first = new Thread(() => stoppedThrew = Record.Exception(throws)) { IsBackground = true, Name = "ConcurrencyTests stopped at its throw" };
            Volatile.Write(ref stopped, first);
            first.Start();
            True(atTheThrow.Wait(TimeSpan.FromMinutes(1)), "the first thread got as far as its exception");

            var others = new Thread(() => besideThrew = Record.Exception(() => beside(what => Volatile.Write(ref doing, what))))
            { IsBackground = true, Name = "ConcurrencyTests beside a thread at its throw" };
            others.Start();
            string? waited = others.Join(TimeSpan.FromSeconds(10)) ? null : Volatile.Read(ref doing);
            goOn.Set();
            True(first.Join(TimeSpan.FromMinutes(1)) && others.Join(TimeSpan.FromMinutes(1)), "both threads came to an end");
            return (waited, besideThrew, stoppedThrew);
        }
        finally
        {
            goOn.Set();
            AppDomain.CurrentDomain.FirstChanceException -= told;
        }
    }

    [Fact]
    public static void AThreadThatIsBeingToldThatANameIsNotThereHoldsNothingThatTheOthersNeed()
    {
        // The two tests above measure, and a lock that only the errors take would pass them on a machine with
        // few processors. This one does not measure. A thread asks for a name that is not registered and is
        // stopped where the error is thrown. While it stands there, another thread asks for a name that is not
        // registered, asks for names that are, and registers a font. None of these may have to wait for it.
        var (fonts, names) = ManyFamilies(40);
        byte[] arrival = TestFonts.Renamed(TestFonts.Small(), "Arrival", "Regular");
        var (waited, besideThrew, stoppedThrew) = BesideAThreadStoppedAtItsThrow<PdfFontNotFoundException>(
            () => fonts.GetFamily("Stal 0001 Bold"),
            doing =>
            {
                doing("another thread that asked for a name that is not registered");
                True(Record.Exception(() => fonts.GetFamily("Stal 0002 Bold")) is PdfFontNotFoundException, "a name that is not registered is an error");
                True(Record.Exception(() => fonts.GetFace("Stal 0004")) is PdfFontNotFoundException, "a face of a name that is not registered is an error");
                True(!fonts.TryGetFamily("Stal 0003 Bold", out _), "a name that is not registered is not found");
                doing("a thread that asked for a family that is registered");
                Equal(names[7], fonts.GetFamily(names[7]).Name);
                Equal(46, fonts.FamilyNames.Count, "names of the collection");
                doing("a thread that registered a font");
                fonts.AddBytes(arrival);
                Equal("Arrival-Regular", fonts.GetFace("Arrival").Name);
            });

        True(waited is null, $"While one thread was being told that a name is not registered, {waited} had to wait for it.");
        True(besideThrew is null, "the other thread failed: " + besideThrew?.Message);
        True(stoppedThrew is PdfFontNotFoundException, "the stopped thread got the exception it was on its way to");
    }

    [Fact]
    public static void AThreadThatRegistersHoldsNothingThatAThreadThatAsksNeeds()
    {
        // Registrations wait for each other, and nothing else waits for them. A thread registers a font that
        // clashes with one that is there, and is stopped where it throws: in the middle of its registration,
        // with everything a registration holds. While it stands there, another thread asks for families, faces
        // and fonts that are registered, uses a face for the first time, asks for names that are not there,
        // and reads what the collection lists. None of these may have to wait.
        var (fonts, names) = ManyFamilies(40);
        byte[] small = TestFonts.Small();
        byte[] clashing = TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Regular"), names[3], "Regular");
        var (waited, besideThrew, stoppedThrew) = BesideAThreadStoppedAtItsThrow<InvalidOperationException>(
            () => fonts.AddBytes(clashing, "a second font of that name"),
            doing =>
            {
                doing("a thread that asked for a family that is registered");
                Equal(names[7], fonts.GetFamily(names[7]).Name);
                True(fonts.TryGetFamily(" " + names[8].ToUpperInvariant(), out var found) && found.Name == names[8], "a family is found by its name");
                doing("a thread that asked for a face and used it for the first time");
                True(fonts.GetFace(names[9]).GetAdvance('M') > 0, "the face loads and measures");
                True(fonts.GetFont(names[10], 12, bold: true).Size == 12, "a font to draw with");
                True(fonts.GetFamily(names[11]).Regular.GetAdvance('M') > 0, "the regular face of a family loads");
                doing("a thread that asked for a name that is not registered");
                True(Record.Exception(() => fonts.GetFamily("Stal 0002 Bold")) is PdfFontNotFoundException, "a name that is not registered is an error");
                True(!fonts.TryGetFamily("Stal 0003", out _), "a name that is not registered is not found");
                doing("a thread that read the names and the skipped files of the collection");
                Equal(46, fonts.FamilyNames.Count, "names of the collection");
                Equal(0, fonts.SkippedFiles.Count, "skipped files");
            });

        True(waited is null, $"While one thread was in the middle of registering a font, {waited} had to wait for it.");
        True(besideThrew is null, "the other thread failed: " + besideThrew?.Message);
        True(stoppedThrew is InvalidOperationException, "the stopped thread got the exception it was on its way to: " + stoppedThrew?.Message);
        // Let go, the registration that clashed has left nothing behind, and the next one goes through.
        Equal("Stall0003-Regular", fonts.GetFace(names[3]).Name);
        Equal(47, fonts.AddBytes(TestFonts.Renamed(small, "Arrival", "Regular")).FamilyNames.Count, "names of the collection after another registration");
    }

    /// <summary>
    /// The font programs a letter embeds: Quill Sans in its four styles; Quill Serif in three; its light and its
    /// black face, each with its italic; Tinos in three styles; and the medium face of Quill Serif.
    /// </summary>
    private const int LetterFontPrograms = 4 + 3 + 2 + 2 + 3 + 1;

    /// <summary>A document set in fonts that are asked for by name, each time they are needed.</summary>
    private static byte[] Letter(PdfFontCollection fonts, int person)
    {
        string word = Word(person);
        var doc = new Document { Title = "Letter " + word, Font = fonts.GetFamily("Quill Sans"), FontSize = 9 + person % 3 };
        var section = doc.AddSection();
        section.AddHeading("Letter for " + word);
        section.AddParagraph().AddText($"Regular {word}, ").AddBold($"bold {word}, ").AddItalic($"italic {word}, ")
            .AddText("both " + word, new TextStyle { Bold = true, Italic = true });
        foreach (string name in new[] { "Quill Serif", "quill serif light", "Quill Serif Black", "Tinos" })
        {
            var paragraph = section.AddParagraph();
            paragraph.TextStyle.Font = fonts.GetFamily(name);
            paragraph.AddText($"{name}: {word} AVATAR To Yo ").AddBold("bold ").AddItalic("italic");
        }
        for (int line = 0; line < 20 + person; line++)
            section.AddParagraph($"Line {line} for {word}, kerned: AV To Wa Yo.").TextStyle.Font = fonts.GetFamily(line % 2 == 0 ? "Quill Sans" : "Quill Serif");
        var pdf = doc.Render();
        using (var g = pdf.Pages[0].CreateGraphics())
            g.DrawString("Stamp " + word, fonts.GetFont("Quill Serif Medium", 8, italic: true), PdfColor.Gray, 30, 30);
        return pdf.ToArray();
    }

    [Fact]
    public static void DocumentsSetInTheFontsOfOneCollectionAtTheSameTimeAreTheDocumentsMadeAlone()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        folder.Write(TestFonts.QuillSerif());

        for (int round = 0; round < 2; round++)
        {
            // What an application has when its first requests come in: a collection whose fonts are registered and
            // not loaded. The threads load them, each font by the thread that needs it first.
            var shared = new PdfFontCollection().AddFolder(folder.Path);
            var made = Together(Threads, thread => Enumerable.Range(0, 2).Select(turn =>
            {
                int person = (thread + turn * 8) % Persons;
                return (Person: person, File: Letter(shared, person));
            }).ToArray());

            for (int thread = 0; thread < Threads; thread++)
                foreach (var (person, file) in made[thread])
                {
                    string what = $"the letter of person {person} from thread {thread}, round {round}";
                    // Made alone: on this thread, from a collection of its own that nothing else has used.
                    var alone = MadeAlone.GetOrAdd("letter " + person, _ => new Lazy<Snapshot>(() => Snapshot.Of(Letter(new PdfFontCollection().AddFolder(folder.Path), person)))).Value;
                    var snapshot = Snapshot.Of(file);
                    Same(alone, snapshot, what);
                    Assert.Contains("Letter for " + Word(person), snapshot.Text);
                    Assert.Contains("Stamp " + Word(person), snapshot.Text);
                    Equal(LetterFontPrograms, FontPrograms(file).Count, "font programs in " + what);
                    for (int other = 0; other < Persons; other++)
                        if (other != person) Assert.False(snapshot.Text.Contains(Mark(other), StringComparison.Ordinal), $"{what} holds text of person {other}.");
                }
        }
    }
}
