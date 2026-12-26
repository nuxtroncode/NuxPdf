using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-151. A locked form that is opened once and saved for each of many people. A save of a document that was
/// opened without its owner password compares it with the file read a second time (see
/// <see cref="FilledLockedFormTests"/>), and every save used to read the file anew and to repeat every save before
/// it: save 700 took forty times as long as save 2. From the second save of a document on, the second reading is
/// now kept from one save to the next; the first save keeps none, so that a document that is saved once pays nothing. These
/// tests hold that a save still decides and writes what it does with a new reading every time, also after a refusal,
/// after a change to the bytes the document was opened from, and after a save that failed part of the way.
/// </summary>
public static class FilledLockedFormManySavesTests
{
    private const string Owner = "owner";

    /// <summary>
    /// The form of the assets, locked so that it may be filled in: the text field "name", the box "agree" and the
    /// radio group "color" with "red" and "blue". Its objects are written one by one, so that a number of it can be
    /// found in the bytes.
    /// </summary>
    internal static byte[] Locked(Action<PdfDocument>? first = null)
    {
        var doc = PdfDocument.Open(Asset("form.pdf"));
        first?.Invoke(doc);
        doc.CompressObjects = false;
        doc.Security.Encrypt("", Owner, PdfPermissions.FillForms | PdfPermissions.Print);
        return doc.ToArray();
    }

    /// <summary>
    /// NUXPDF-154. A save that failed while the document was being written, because the program made something hold itself,
    /// has written part of it: what is before that thing in the file. Once that is taken back the form is saved again, and
    /// what may not be changed is refused as ever. It was refused for the order of the entries of the metadata.
    /// </summary>
    [Theory]
    [InlineData("the catalog")]
    [InlineData("the page")]
    [InlineData("the field")]
    [InlineData("the information")]
    public static void AFormIsSavedAgainAfterASaveThatFailedWhileItWasWritten(string where)
    {
        foreach (int before in new[] { 0, 1, 2 })
        {
            var doc = PdfDocument.Open(LockedWithMetadata());
            doc.Form!["name"].SetValue("Ada Lovelace");
            for (int save = 0; save < before; save++) doc.ToArray();
            var holder = where switch { "the catalog" => doc.Catalog, "the page" => doc.Pages[0].Dictionary, "the field" => doc.Form["name"].Dictionary, _ => doc.Trailer.GetDict("Info")! };
            for (int failure = 0; failure < 2; failure++)
            {
                holder["Itself"] = holder;
                Assert.Contains("holds itself", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
                holder.Remove("Itself");
            }
            holder.Set("Other", 1L);
            Refusal(doc, "something other than the values of fields was changed");
            holder.Remove("Other");
            doc.Form["name"].SetValue("Grace Hopper");
            var read = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
            Equal("Grace Hopper", read.Form!["name"].Value, $"{where}, after {before} saves:");
            True(!read.Security.HasOwnerAccess, "owner access without the password");
        }
    }

    private static string Refusal(PdfDocument doc, string says)
    {
        using var stream = new MemoryStream();
        string message = Assert.Throws<PdfPasswordException>(() => doc.Save(stream)).Message;
        True(message.Contains(says, StringComparison.Ordinal), $"The refusal does not say '{says}': {message}");
        Equal(0L, stream.Length, "what a refused save wrote");
        return message;
    }

    /// <summary>What a saved file holds, without its protection and without what differs from one save to the next by chance.</summary>
    private static string Plain(byte[] saved)
    {
        var doc = PdfDocument.Open(saved, Owner);
        string time = $"{doc.Info.ModificationDate:O} ";
        doc.Security.RemoveEncryption();
        doc.Reproducible = true;
        return time + Convert.ToBase64String(doc.ToArray());
    }

    /// <summary>
    /// Where the text field "name" says how high on the page it is, in the bytes of a file of <see cref="Locked"/>: the
    /// last digit of the 710 in its /Rect, which is 0. A number is not encrypted.
    /// </summary>
    private static int PlaceOfTheNameField(byte[] file)
    {
        int at = file.AsSpan().IndexOf("/Rect [130 710 380 732]"u8);
        True(at > 0, "the file has the place of the field 'name' in the clear");
        return at + "/Rect [130 71".Length;
    }

    [Fact]
    public static void ManySavesReadTheFileASecondTimeTwice()
    {
        var doc = PdfDocument.Open(Locked());
        for (int person = 1; person <= 60; person++)
        {
            doc.Form!["name"].SetValue("Person " + person);
            doc.Form["agree"].SetChecked(person % 2 == 0);
            doc.Form["color"].SetValue(person % 3 == 0 ? "red" : "blue");
            byte[] saved = person % 20 == 0 ? TestOutput.Record(doc.ToArray(), Owner) : doc.ToArray();
            var read = PdfDocument.Open(saved);
            Equal("Person " + person, read.Form!["name"].Value, $"save {person}: the name");
            Equal(person % 2 == 0, read.Form["agree"].IsChecked, $"save {person}: the box");
            Equal(person % 3 == 0 ? "red" : "blue", read.Form["color"].Value, $"save {person}: the radio group");
            True(!read.Security.HasOwnerAccess, $"save {person}: owner access without the password");
        }
        Equal(2, doc.SecondReadings, "how often 60 saves read the file a second time");
    }

    /// <summary>
    /// The first save keeps no second reading, whether it saved or was refused; the second reads anew and keeps it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheFirstSaveKeepsNoSecondReadingAndTheSecondDoes(bool firstIsRefused)
    {
        var doc = PdfDocument.Open(Locked());
        doc.Form!["name"].SetValue("Ada Lovelace");
        if (firstIsRefused)
        {
            doc.Catalog.Set("Other", 1L);
            Refusal(doc, "/Other differs");
            doc.Catalog.Remove("Other");
        }
        else doc.ToArray();
        Equal(1, doc.SecondReadings, "second readings of the first save");
        Equal("Ada Lovelace", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "the second save");
        Equal(2, doc.SecondReadings, "second readings of two saves");
        doc.Form["name"].SetValue("Grace Hopper");
        Equal("Grace Hopper", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "the third save");
        Equal(2, doc.SecondReadings, "second readings of three saves");
    }

    /// <summary>
    /// Dispose lets go of the second reading and of nothing else: the document is saved after it as before it, and
    /// refused as before it, with a new reading.
    /// </summary>
    [Fact]
    public static void ADisposedDocumentIsSavedAndRefusedAsBefore()
    {
        byte[] file = Locked();
        var doc = PdfDocument.Open(file);
        var other = PdfDocument.Open(file);
        other.KeepsNoSecondReading = true;
        foreach (var one in new[] { doc, other })
        {
            int asked = 0;
            one.Clock = () => new DateTimeOffset(2021, 3, 4, 5, 6, 7, TimeSpan.Zero).AddHours(asked++);
        }
        for (int step = 1; step <= 6; step++)
        {
            foreach (var one in new[] { doc, other })
            {
                one.Form!["name"].SetValue("Person " + step);
                if (step == 4) one.Catalog.Set("Other", 1L);
                if (step == 5) one.Catalog.Remove("Other");
            }
            doc.Dispose();
            if (step == 4) Equal(Refusal(other, "/Other differs"), Refusal(doc, "/Other differs"), "the refusal after Dispose");
            else Equal(Plain(other.ToArray()), Plain(doc.ToArray()), $"save {step} after Dispose");
        }
        Equal(6, doc.SecondReadings, "second readings of a document that is disposed before each of six saves");
        doc.ToArray();
        doc.ToArray();
        Equal(6, doc.SecondReadings, "second readings after two more saves without Dispose");
        doc.Dispose();
        doc.ToArray();
        doc.ToArray();
        Equal(7, doc.SecondReadings, "second readings after a Dispose and two more saves");
    }

    /// <summary>A refusal leaves the second reading as good as it was: what was changed is in this document, not in that one.</summary>
    [Fact]
    public static void AnotherChangeAfterManySavesIsRefusedAndTakenBackItIsSaved()
    {
        var doc = PdfDocument.Open(Locked());
        for (int person = 1; person <= 5; person++)
        {
            doc.Form!["name"].SetValue("Person " + person);
            doc.ToArray();
        }
        doc.Catalog.Set("Other", 1L);
        doc.Form!["name"].SetValue("Person 6");
        string first = Refusal(doc, "something other than the values of fields was changed. The first difference is in the document catalog");
        True(first.Contains("/Other differs"), first);
        doc.Form["agree"].SetChecked(true);
        Equal(first, Refusal(doc, "/Other differs"), "the second refusal");
        doc.Catalog.Remove("Other");
        var read = PdfDocument.Open(doc.ToArray());
        Equal("Person 6", read.Form!["name"].Value, "the name, saved after the change was taken back");
        True(read.Form["agree"].IsChecked, "the box, set between two refusals");
        True(!read.Catalog.ContainsKey("Other"), "the saved file has the change that was taken back");
        // A change to an object that no earlier save changed, and one that is in the document as a stream.
        var content = Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get("Contents")!.Resolve());
        byte[] data = content.RawData.ToArray();
        content.RawData = (byte[])[.. data, (byte)' '];
        Refusal(doc, "the content of page 1");
        content.RawData = data;
        doc.ToArray();
        Equal(2, doc.SecondReadings, "how often the file was read a second time");
    }

    /// <summary>
    /// The second reading stands for the bytes the document was opened from as they are when it is saved, as a new
    /// reading does. After a first save this document has read all of the file, so only the second reading tells.
    /// </summary>
    [Fact]
    public static void BytesThatWereChangedAfterASaveAreReadAgain()
    {
        byte[] bytes = Locked();
        int place = PlaceOfTheNameField(bytes);
        var doc = PdfDocument.Open(bytes);
        doc.Form!["name"].SetValue("Ada Lovelace");
        doc.ToArray();
        doc.ToArray();
        Equal(2, doc.SecondReadings, "second readings of two saves");

        bytes[place] = (byte)'3';
        Refusal(doc, "something other than the values of fields was changed. The first difference is in the form field or widget 'name'");
        Equal(3, doc.SecondReadings, "second readings after the bytes were changed");
        doc.Form["agree"].SetChecked(true);
        Refusal(doc, "/Rect differs");
        Equal(3, doc.SecondReadings, "second readings after a second refusal over the same bytes");

        bytes[place] = (byte)'0';
        True(PdfDocument.Open(doc.ToArray()).Form!["agree"].IsChecked, "the box, saved once the bytes are the file again");
        Equal(4, doc.SecondReadings, "second readings after the bytes were put back");
        doc.ToArray();
        Equal(4, doc.SecondReadings, "second readings after one more save");

        // A change that is made and taken back between two saves was never read.
        bytes[place] = (byte)'9';
        bytes[place] = (byte)'0';
        doc.ToArray();
        Equal(4, doc.SecondReadings, "second readings after a change that was taken back before the save");
    }

    [Fact]
    public static void AReadOnlyFieldThatIsSetAfterASaveIsRefusedAtEverySaveAfterIt()
    {
        var doc = PdfDocument.Open(Locked(form => form.Form!["name"].Dictionary.Set("Ff", 1L)));
        doc.Form!["agree"].SetChecked(true);
        doc.ToArray();
        doc.ToArray();
        doc.Form["name"].SetValue("Ada Lovelace");
        string first = Refusal(doc, "the field 'name' was set, and the file marks it as read-only");
        doc.Form["agree"].SetChecked(false);
        Equal(first, Refusal(doc, "the field 'name' was set, and the file marks it as read-only"), "the second refusal");
        Equal(first, Refusal(doc, "the field 'name' was set, and the file marks it as read-only"), "the third refusal");
    }

    /// <summary>
    /// A call that the file as it was opened refuses stops the work on the second reading part of the way. What is left
    /// of it is not used again: the next save reads the file anew, and comes to the same refusal.
    /// </summary>
    [Fact]
    public static void ASaveThatFailsOnTheSecondReadingLeavesNoneBehind()
    {
        var doc = PdfDocument.Open(Locked());
        doc.Form!["name"].SetValue("Ada Lovelace");
        doc.ToArray();
        doc.ToArray();
        Equal(2, doc.SecondReadings, "second readings of the first two saves");
        var states = doc.Form["agree"].Dictionary.GetDict("AP")!.GetDict("N")!;
        states["Perhaps"] = states.Get("Yes")!;
        doc.Form["name"].SetValue("Grace Hopper");
        doc.Form["agree"].SetValue("Perhaps");
        string first = Refusal(doc, "setting its fields again on the file as it was opened failed");
        Equal(2, doc.SecondReadings, "second readings when the kept one was taken further and failed");
        Equal(first, Refusal(doc, "setting its fields again on the file as it was opened failed"), "the second refusal");
        Equal(3, doc.SecondReadings, "second readings of the save after the one that failed");
        Equal(first, Refusal(doc, "setting its fields again on the file as it was opened failed"), "the third refusal");
        Equal(4, doc.SecondReadings, "second readings of the save after that");
    }

    /// <summary>
    /// A file as <see cref="FilledLockedFormTests"/> has them, with the text field "name" and the box "agree", and with
    /// metadata that every save brings up to date and whose stream has /Length first, as the real forms have it: what
    /// a save does to such a document depends on whether it was written before.
    /// </summary>
    private static byte[] LockedWithMetadata() => ProtectionKeptTests.ProtectedWith("AES-256, revision 6", unchecked((int)0xFFFFF0C0) | (int)(PdfPermissions.FillForms | PdfPermissions.Print), "", encryptMetadata: true, certified: false, (text, data) =>
    {
        const string Widget = "/Type /Annot /Subtype /Widget /P 3 0 R /F 4";
        string Drawing(int number, string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 16]", data(number, System.Text.Encoding.ASCII.GetBytes(content)));
        return (
            $" /AcroForm <</Fields [8 0 R 9 0 R] /DA {text(1, "/F1 10 Tf 0 g")} /DR <</Font <</F1 4 0 R>>>>>>",
            " /Annots [8 0 R 9 0 R]",
            [
                $"<</FT /Tx /T {text(8, "name")} /V {text(8, "as published")} /Rect [130 710 380 732] {Widget}>>",
                $"<</FT /Btn /T {text(9, "agree")} /V /Off /AS /Off /Rect [20 125 120 141] {Widget} /AP <</N <</Yes 10 0 R /Off 11 0 R>>>>>>",
                Drawing(10, "0 0 16 16 re f"),
                Drawing(11, "0 0 16 16 re S"),
            ]);
    }, wholeXmp: true);

    /// <summary>
    /// The same work on two documents, one that keeps its second reading and one that reads the file anew at every
    /// save, as every document did before: values, saves, other changes that are made and taken back, bytes that are
    /// changed and put back, and a catalog, a page or a field that holds itself for a while, so that a save fails while this document is
    /// written and before the second reading is touched. Every save is refused by both with the same words, fails in
    /// both with the same words, or gives the same file.
    /// </summary>
    [Theory]
    [InlineData("the form of the assets")]
    [InlineData("a form with metadata that every save brings up to date")]
    public static void EverySaveIsWhatASaveWithANewReadingGives(string kind)
    {
        bool assets = kind == "the form of the assets";
        byte[] file = assets ? Locked() : LockedWithMetadata();
        int place = PlaceOfTheNameField(file);
        int saved = 0, refused = 0, refusedByBytes = 0, failed = 0, savedAfterOne = 0;
        // What holds itself for a while: the catalog, which is written first, and what is written after some of the rest.
        static PdfDictionary Holder(PdfDocument doc, int which) => which switch { 0 => doc.Catalog, 1 => doc.Pages[0].Dictionary, _ => doc.Form!["agree"].Dictionary };
        for (int seed = 0; seed < 160; seed++)
        {
            var random = new Random(seed);
            var documents = new (byte[] Bytes, PdfDocument Doc)[2];
            for (int which = 0; which < 2; which++)
            {
                byte[] bytes = (byte[])file.Clone();
                var doc = PdfDocument.Open(bytes);
                doc.KeepsNoSecondReading = which == 1;
                int asked = 0;
                doc.Clock = () => new DateTimeOffset(2021, 3, 4, 5, 6, 7, TimeSpan.Zero).AddHours(asked++);
                documents[which] = (bytes, doc);
            }
            var log = new System.Text.StringBuilder($"{kind}, seed {seed}:");
            int other = 0;
            bool bytesChanged = false, holdsItself = false, notSavedBefore = false;
            int steps = random.Next(3, 18), savesBefore = saved + refused + failed;
            for (int step = 0; step < steps; step++)
            {
                int what = step == steps - 1 ? 0 : random.Next(14);
                int which = random.Next(3);
                // Before its first save a document has not read all of the file, and reads the changed bytes itself.
                if (what == 11 && saved + refused + failed == savesBefore) what = 4;
                string value = "Person " + random.Next(1000);
                bool on = random.Next(2) == 0;
                log.Append(' ').Append(what);
                if (what <= 3)
                {
                    var results = documents.Select(one =>
                    {
                        using var stream = new MemoryStream();
                        try { one.Doc.Save(stream); }
                        catch (PdfPasswordException refusal) { return "refused: " + refusal.Message; }
                        catch (InvalidOperationException failure) { return "failed: " + failure.Message; }
                        return Plain(stream.ToArray());
                    }).ToList();
                    True(results[0] == results[1], $"{log}: the document that keeps its second reading and the one that reads anew differ.\n{results[0][..Math.Min(600, results[0].Length)]}\n{results[1][..Math.Min(600, results[1].Length)]}");
                    string expected = holdsItself ? "failed: " : other > 0 || bytesChanged ? "refused: " : "";
                    string got = results[0].StartsWith("failed: ", StringComparison.Ordinal) ? "failed: " : results[0].StartsWith("refused: ", StringComparison.Ordinal) ? "refused: " : "";
                    Equal(expected, got, $"{log}: how the save ended: {results[0][..Math.Min(900, results[0].Length)]}");
                    if (got == "failed: ") failed++; else if (got == "refused: ") refused++; else saved++;
                    if (got == "refused: " && bytesChanged && other == 0) refusedByBytes++;
                    if (got == "" && notSavedBefore) savedAfterOne++;
                    notSavedBefore = got != "";
                    continue;
                }
                foreach (var (bytes, doc) in documents)
                    switch (what)
                    {
                        case 4 or 5: doc.Form!["name"].SetValue(value); break;
                        case 6: doc.Form!["agree"].SetChecked(on); break;
                        case 7: if (assets) doc.Form!["color"].SetValue(on ? "red" : "blue"); else doc.Form!["agree"].SetValue(on ? "Yes" : "Off"); break;
                        case 8: doc.Catalog.Set("Other", 1L); break;
                        case 9: doc.Catalog.Remove("Other"); break;
                        case 10: if ((other & 2) == 0) doc.Pages[0].Dictionary.Set("Other", 1L); else doc.Pages[0].Dictionary.Remove("Other"); break;
                        case 11: bytes[place] = bytes[place] == (byte)'0' ? (byte)'7' : (byte)'0'; break;
                        case 12: Holder(doc, which)["Itself"] = Holder(doc, which); break;
                        default: for (int one = 0; one < 3; one++) Holder(doc, one).Remove("Itself"); break;
                    }
                if (what == 8) other |= 1;
                if (what == 9) other &= ~1;
                if (what == 10) other ^= 2;
                if (what == 11) bytesChanged = !bytesChanged;
                if (what is 12 or 13) holdsItself = what == 12;
            }
            True(documents[0].Doc.SecondReadings <= documents[1].Doc.SecondReadings, $"{log}: second readings");
        }
        True(saved > 100 && refused > 100 && refusedByBytes > 5 && failed > 20 && savedAfterOne > 5, $"saved {saved}, refused {refused}, of them for the bytes alone {refusedByBytes}, failed {failed}, saved after a save that was refused or failed {savedAfterOne}");
    }
}

/// <summary>
/// NUXPDF-151: what a document holds on to does not grow with its saves, apart from the list of the calls that set its
/// fields. The memory of the whole program is measured, so this runs while no other test does.
/// </summary>
[Collection(Alone)]
public static class FilledLockedFormHeldMemoryTests
{
    private const string Alone = "The memory a locked form holds on to, measured while no other test runs";

    [CollectionDefinition(Alone, DisableParallelization = true)]
    public sealed class MeasuredAlone;

    [Fact]
    public static void ManySavesHoldOnToNoMoreThanFew()
    {
        var doc = PdfDocument.Open(FilledLockedFormManySavesTests.Locked());
        long after100 = 0;
        for (int person = 1; person <= 700; person++)
        {
            doc.Form!["name"].SetValue("Person " + person % 10);
            using var stream = new MemoryStream();
            doc.Save(stream);
            if (person == 100) after100 = GC.GetTotalMemory(forceFullCollection: true);
        }
        long after700 = GC.GetTotalMemory(forceFullCollection: true);
        Equal(2, doc.SecondReadings, "how often 700 saves read the file a second time");
        // The list has an entry for each call and each save, here and in the second reading: a few hundred bytes a save.
        True(after700 - after100 < 600 * 1000, $"600 more saves hold on to {after700 - after100:N0} bytes more");
        GC.KeepAlive(doc);
    }
}

/// <summary>NUXPDF-151: what a save of a locked form costs does not grow with the saves before it.</summary>
public static class FilledLockedFormCostTests
{
    [Fact]
    public static void ASaveAfterManySavesCostsWhatTheThirdOneCosts()
    {
        var doc = PdfDocument.Open(FilledLockedFormManySavesTests.Locked());
        // One save takes less time than the step in which Windows counts the time of a thread, so Used is taken and not Seconds.
        var costs = new List<(double Used, long Bytes)>();
        for (int person = 1; person <= 320; person++)
        {
            double started = ThreadCpu.Used();
            long bytes = ThreadCpu.Cost(() =>
            {
                doc.Form!["name"].SetValue("Person " + person % 10);
                using var stream = new MemoryStream();
                doc.Save(stream);
            }).Bytes;
            costs.Add((ThreadCpu.Used() - started, bytes));
        }
        Equal(2, doc.SecondReadings, "how often 320 saves read the file a second time");
        // The first two saves read the file a second time and are left out. Thirty saves each. Of the processor the
        // least counts, because what else the machine does only adds to it: the middle one of neighbouring saves
        // differed by nearly two times with nothing changed. Of the bytes the middle one counts.
        (double Used, long Bytes) Cost(int from) => (costs.Skip(from).Take(30).Min(cost => cost.Used), costs.Skip(from).Take(30).Select(cost => cost.Bytes).Order().ElementAt(15));
        var early = Cost(2);
        var late = Cost(290);
        string measured = $"Saves 3 to 32 allocate {early.Bytes:N0} bytes, saves 291 to 320 {late.Bytes:N0} bytes and take {late.Used / early.Used:0.00} times as long.";
        True(late.Bytes < early.Bytes * 1.5, measured);
        InTime(late.Used < early.Used * 2, measured);
    }
}
