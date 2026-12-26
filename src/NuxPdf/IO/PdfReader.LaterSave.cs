using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.IO;

// NUXPDF-110. A file that was changed after it was made has a save for each change: the objects that changed, a
// table for them and a line ('startxref') that says where the table is. A reader starts from the last such line.
// Where the last save lost its line, the line of the save before it is the last one, and the document would be
// read as it was before, with nothing to show that something is missing.
//
// So what follows the line that is used is looked at. In a sound file that is the end of the file, and nothing
// more is done. Another file (it begins with '%PDF-') and anything that does not begin as a save does (with an
// object or with the word 'xref') are left alone, as they always were. A later save is read when its table is
// whole and names the table that the line leads to as the one before it: then only the line is lost. In every
// other case nobody can tell whether the objects of that save are all there, and using them would mix two states
// of the document. The earlier save is read, and a warning says so.
internal sealed partial class PdfReader
{
    // What is to be said of a later save, once it is known that the tables could be used.
    private (PdfWarningKind Kind, string Message, int At)? _laterSave;
    // Whether that later save has its table, which only could not be used: its end is not lost.
    private bool _laterTableUnused;
    // Where the tables are that the last line of the file led to, when nothing follows that line.
    private HashSet<long>? _tablesRead;

    /// <summary>Reads the tables from the one a 'startxref' line names, or from that of a later save that lost its line.</summary>
    /// <param name="offset">Where the line says the table is.</param>
    /// <param name="line">Where the line begins.</param>
    /// <param name="after">Where the line ends.</param>
    private void ReadTablesOfTheLastSave(long offset, int line, int after)
    {
        _laterSave = null;
        _tablesRead = null;
        _laterTableUnused = false;
        int begins = WhereALaterSaveBegins(after);
        if (begins < 0)
        {
            var read = _tablesRead = ReadTablesFrom(offset, out int end);
            ReadALaterSaveThatTheLineDoesNotLeadTo(offset, end, line, read);
            return;
        }
        string lost = "Its table, which says which objects it changed, is missing or not whole.";
        int table = LastTable(begins, _d.Length, d => d.ContainsKey("Root") && d["Prev"] is PdfNumber prev && Placed(prev.AsLong) == offset);
        if (table >= 0)
        {
            try
            {
                ReadTablesFrom(table, out _);
                _laterSave = (PdfWarningKind.CrossReferenceRebuilt, Say($"The line that says where the table of the last save is ('startxref') is missing or not whole: the end of the file is lost. The table was found at byte {table}, by the table before it that it names, and the file is read from there."), table);
                return;
            }
            catch (PdfFormatException e) when (!e.IsRefusal) { lost = Unused(e.Message); }
            // A cross-reference stream that is packed in a way NuxPdf cannot unpack.
            catch (PdfNotSupportedException e) { lost = Unused(e.Message); }
            string Unused(string why)
            {
                // Nothing of that table is kept. The trailer is that of the table that is read next.
                _xref.Clear();
                return Say($"Its table, at byte {table}, cannot be used: ") + why;
            }
        }
        int whole = 0;
        var rest = _d.AsSpan(begins);
        for (int next; (next = rest.IndexOf("endobj"u8)) >= 0; rest = rest[(next + 6)..]) whole++;
        // Set before the table is read: where that one cannot be used either, the objects are looked for, and what is said of the later save is said then.
        _laterSave = (PdfWarningKind.LastSaveNotRead, Say($"The file was saved again after the save that is read, and the end of that later save is lost. It begins at byte {begins}. ") + lost
            + Say($" Whether all its objects are there cannot be told without the table, so the {whole} that are whole are not used: the document is shown as it was before that save."), begins);
        var tables = ReadTablesFrom(offset, out _);
        // Nothing but a table follows the word, so that save has no objects of its own.
        if (_d[begins] == 'x' && StreamThatTheLostTableNamed(begins, tables) is { } stream)
            _laterSave = (PdfWarningKind.LastSaveNotRead, _laterSave.Value.Message + Say($" That save was a table and no more. The table that is read has objects as free that the cross-reference stream at byte {stream} lists, which no table names: a file written for old and new readers has such a stream, and the table that is lost named it. The stream was read for those objects."), begins);
    }

    /// <summary>
    /// NUXPDF-140. A file that is written for old and new readers has objects in object streams, which its table
    /// has as free, and a cross-reference stream that lists them. A table names that stream (/XRefStm), and it can
    /// be a table of its own at the end of the file, with no entries. Where that one is cut off, the table before
    /// it is read, and every object in an object stream is missing: the page tree for one, so the document has no
    /// pages. So the last cross-reference stream before the table that is lost is looked for. One that no table
    /// names is read as the lost table would have had it read: for the objects that the tables have as free, and
    /// those they do not have.
    /// </summary>
    /// <param name="begins">Where the table that is lost begins.</param>
    /// <param name="read">Where the tables are that were read.</param>
    /// <returns>Where the stream is, or null when there is none or it changes nothing.</returns>
    private int? StreamThatTheLostTableNamed(int begins, HashSet<long> read)
    {
        int stream = LastTable(0, begins, d => true, table: false);
        if (stream < 0 || read.Contains(stream)) return null;
        var entries = _xref.ToArray();
        var free = new HashSet<int>(ByNumber.Instance);
        foreach (var (number, entry) in entries) if (entry.Type == 0) free.Add(number);
        try
        {
            ReadXrefSection(stream, free, out _, out _);
            if (_xref.Count > entries.Length || free.Any(number => _xref[number].Type != 0)) return stream;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { }
        catch (PdfNotSupportedException) { }
        _xref.Clear();
        foreach (var (number, entry) in entries) _xref[number] = entry;
        return null;
    }

    /// <summary>
    /// NUXPDF-199. A file that is written for old and new readers and is cut off exactly before the last table, the
    /// one that names the cross-reference stream, ends as a whole file does: with the table before it and its line.
    /// Nothing follows that shows a loss, and every object in an object stream is missing. Where the page tree is
    /// one of them, the document has no pages, and that is what shows it: no file has its page tree as free. Then
    /// the stream is looked for and read as the lost table would have had it read. A file that has its page tree
    /// costs nothing for this.
    /// </summary>
    /// <param name="catalog">The document catalog, as the tables lead to it.</param>
    private void ReadTheStreamOfALastTableThatIsCutOff(PdfDictionary catalog)
    {
        if (_laterSave != null || _tablesRead is not { } read) return;
        if (catalog["Pages"] is not PdfRef { Number: > 0 } pages) return;
        bool free = _xref.TryGetValue(pages.Number, out var entry);
        if (free && entry.Type != 0) return;
        var before = _xref.ToArray();
        if (StreamThatTheLostTableNamed(_d.Length, read) is not { } stream) return;
        if (!_xref.TryGetValue(pages.Number, out entry) || entry.Type == 0)
        {
            // The stream does not have what was looked for either. Nothing says then that it belongs to the
            // tables that were read, so what it lists is not used, as it was not before.
            _xref.Clear();
            foreach (var (number, was) in before) _xref[number] = was;
            return;
        }
        _laterSave = (PdfWarningKind.CrossReferenceRebuilt, Say($"The table of the file {(free ? "has" : "does not have")} object {pages.Number}, which leads to the pages of the document{(free ? ", as free" : "")}, and the cross-reference stream at byte {stream}, which no table names, lists it. A file written for old and new readers has such a stream and a last table of its own that names it: the file is cut off before that table. The stream was read for the objects that the tables have as free or do not have."), stream);
    }

    /// <summary>
    /// NUXPDF-139. For a rebuild, which takes of each object the one that stands last in the file: what was said, or
    /// was to be said, of a later save is no longer so. A later save that is cut off has objects among those, and
    /// nothing says whether they are all there: the document can be a mix of two states, and a warning says that.
    /// One that has no object left, only the beginning of its table or of its first object, changes nothing: the
    /// document is still the one before that save, and that warning stays.
    /// </summary>
    /// <param name="all">Every object that stands by itself, in the order of the file.</param>
    private void SayWhatARebuildTakesOfALaterSave(List<(int Number, int At)> all)
    {
        if (_laterSave is not { } save) return;
        if (save.Kind != PdfWarningKind.LastSaveNotRead)
        {
            // That the file is read from a table that was found is not so. Where it has been said already,
            // because the table was set aside afterwards, it stays said, and the warning of the rebuild follows it.
            _laterSave = null;
            return;
        }
        if (all.Count == 0 || all[^1].At < save.At) return;
        _log.Withdraw(save.Kind, save.Message, null, save.At);
        _laterSave = null;
        Warn(PdfWarningKind.CrossReferenceRebuilt,
            Say($"The file was saved again after the save that its last 'startxref' line belongs to, and {(_laterTableUnused ? "the table of that later save cannot be used" : "the end of that later save is lost, with its table")}. It begins at byte {save.At}. The objects of the file were looked for, and of each the one that stands last in the file is used: an object of the later save where it is still there, and the one of the save before it where it is not. Whether all the objects of the later save are there cannot be told without its table, so the document can be a mix of two states."),
            offset: save.At);
    }

    /// <summary>
    /// Where a save begins after the end of the one that is read, or -1: at the end of the file, at another file
    /// and at anything that is not the beginning of a save.
    /// </summary>
    private int WhereALaterSaveBegins(int after)
    {
        int at = after;
        while (at < _d.Length)
        {
            if (PdfParser.IsWs(_d[at])) { at++; continue; }
            if (_d[at] != '%') break;
            // The line '%%EOF' is a comment like any other. A header is the beginning of another file.
            if (_d.AsSpan(at).StartsWith("%PDF-"u8)) return -1;
            while (at < _d.Length && _d[at] != '\n' && _d[at] != '\r') at++;
        }
        if (at >= _d.Length) return -1;
        var rest = _d.AsSpan(at);
        if (rest.StartsWith("xref"u8) && (rest.Length == 4 || PdfParser.IsWs(rest[4]))) return at;
        // The two numbers and the word 'obj' that an object begins with, and the word ends there.
        var p = new PdfParser(_d, null, at);
        if (p.StartsAnObject()) return p.Pos >= _d.Length || PdfParser.IsWs(_d[p.Pos]) || PdfParser.IsDelim(_d[p.Pos]) ? at : -1;
        return IsCutOffWhereASaveBegins(rest) ? at : -1;
    }

    /// <summary>
    /// NUXPDF-140. Whether the file ends within the first bytes of a save: in the word 'xref', or in the two numbers
    /// and the word 'obj' that an object begins with, as '12 0 ob' does. Nothing else follows the end of a file and reads so.
    /// </summary>
    private static bool IsCutOffWhereASaveBegins(ReadOnlySpan<byte> rest)
    {
        if (rest.Length < 4) { if ("xref"u8.StartsWith(rest)) return true; }
        int at = 0;
        for (int number = 0; number < 2; number++)
        {
            int digits = at;
            while (at < rest.Length && rest[at] is >= (byte)'0' and <= (byte)'9') at++;
            if (at == digits) return false;
            if (at == rest.Length) return true;
            int space = at;
            while (at < rest.Length && PdfParser.IsWs(rest[at])) at++;
            if (at == space) return false;
            if (at == rest.Length) return true;
        }
        return "ob"u8.StartsWith(rest[at..]);
    }

    /// <summary>
    /// NUXPDF-139. The line can name the table of an earlier save although a later save follows that is whole, with
    /// its table: a program wrote the old number again, or a digit of it is damaged and still leads to a table.
    /// The document would be read as it was before, with nothing to show that something is missing.
    ///
    /// In a sound file the line follows the table it names, and no more than that is looked at. Otherwise the last
    /// table before the line is looked for, where a trailer or the end of an object stands before the line. A file
    /// that is written to be shown while it is loaded has such a table too, and the table that the line names leads
    /// to it: that one was read then, and nothing is done. A table that leads to the one the line names, by the
    /// tables before it that each names, is that of a later save, and the file is read from it. Any other is left alone.
    /// </summary>
    /// <param name="offset">Where the line says the table is.</param>
    /// <param name="end">Where that table ends.</param>
    /// <param name="line">Where the line begins.</param>
    /// <param name="read">Where the tables are that were read.</param>
    private void ReadALaterSaveThatTheLineDoesNotLeadTo(long offset, int end, int line, HashSet<long> read)
    {
        var p = new PdfParser(_d, null, end);
        p.SkipWs();
        if (p.Match("endobj")) p.SkipWs();
        if (p.Pos >= line) return;
        // What stands before the line says which kind of table to look for, so that a large file is not read through for a word it does not have.
        int before = BeforeCommentsAndLines(p.Pos, line);
        var last = _d.AsSpan(p.Pos, before - p.Pos);
        bool trailer = last.EndsWith(">>"u8), stream = last.EndsWith("endobj"u8) || last.EndsWith("endstream"u8);
        if (!trailer && !stream) return;
        // NUXPDF-199. A table that names one before it is that of a later save, also where it does not name the catalog.
        PdfNumber? earlier = null;
        bool catalog = false;
        int table = LastTable(p.Pos, before, d => (catalog = d.ContainsKey("Root")) | (earlier = d["Prev"] as PdfNumber) != null, trailer, stream);
        if (table < 0 || read.Contains(table)) return;
        var (entries, names) = (_xref.ToArray(), Trailer);
        _xref.Clear();
        // Without the catalog its trailer leads to no document: the objects would have to be looked for, and that can find fewer than the tables do.
        string why = "Its trailer does not name the document catalog (/Root).";
        try
        {
            if (!catalog) { }
            else if (ReadTablesFrom(table, out _).Contains(offset))
            {
                _laterSave = (PdfWarningKind.CrossReferenceRebuilt, Say($"The line that says where the table of the last save is ('startxref') gives byte {offset - _placesFrom}{FromTheHeader}, and that is the table of an earlier save. A later save follows it: its table, at byte {table}, leads to that one by the table before it that each table names. The file is read from the table of the later save."), table);
                return;
            }
            else why = "The tables it leads to, by the table before it that each table names, are not those that the line leads to.";
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { why = e.Message; }
        catch (PdfNotSupportedException e) { why = e.Message; }
        _xref.Clear();
        foreach (var (number, entry) in entries) _xref[number] = entry;
        Trailer = names;
        // One that names no table before it is not of a later save of this file, and is left alone.
        if (earlier is null) return;
        _laterTableUnused = true;
        _laterSave = (PdfWarningKind.LastSaveNotRead, Say($"The line that says where the table of the last save is ('startxref') gives byte {offset - _placesFrom}{FromTheHeader}, and a later save follows the table that is there. The table of that later save, at byte {table}, names byte {earlier.AsLong}{FromTheHeader} for the table before it, and cannot be used: {why} Whether the objects of that save go with those of the table that the line names cannot be told, so they are not used: the document is shown as it was before that save."), p.Pos);
    }

    /// <summary>
    /// NUXPDF-199. Where what stands before a place ends, when the comments and the 'startxref' lines that stand last
    /// in it are left aside, with the white space around them: a program can write a comment between the table of a
    /// save and the line that leads to it, and a line that is added to a file follows the line the file had.
    /// </summary>
    /// <param name="from">Where to stop.</param>
    /// <param name="before">The place.</param>
    private int BeforeCommentsAndLines(int from, int before)
    {
        while (true)
        {
            while (before > from && PdfParser.IsWs(_d[before - 1])) before--;
            // The number of a line, after the word.
            int digits = before;
            while (digits > from && _d[digits - 1] is >= (byte)'0' and <= (byte)'9') digits--;
            int word = digits;
            while (word > from && PdfParser.IsWs(_d[word - 1])) word--;
            if (digits < before && word < digits && _d.AsSpan(from, word - from).EndsWith("startxref"u8)) { before = word - 9; continue; }
            // A line that begins with '%'.
            int start = before;
            while (start > from && _d[start - 1] is not ((byte)'\n' or (byte)'\r')) start--;
            int first = start;
            while (first < before && PdfParser.IsWs(_d[first])) first++;
            if (first == before || _d[first] != '%') return before;
            before = start;
        }
    }

    /// <summary>
    /// Where the last table or cross-reference stream between two places is, when it is whole and its trailer, or
    /// the dictionary of the stream, is what is looked for; -1 otherwise. No other is looked at, so this takes no
    /// longer than what stands between the places is long.
    /// </summary>
    /// <param name="begins">The first place.</param>
    /// <param name="end">The place after the last.</param>
    /// <param name="fits">Whether a trailer is what is looked for.</param>
    /// <param name="table">Whether a table is looked for.</param>
    /// <param name="stream">Whether a cross-reference stream is looked for.</param>
    private int LastTable(int begins, int end, Func<PdfDictionary, bool> fits, bool table = true, bool stream = true)
    {
        var rest = _d.AsSpan(begins, end - begins);
        try
        {
            int trailer = table ? rest.LastIndexOf("trailer"u8) : -1;
            if (trailer >= 0)
            {
                // The word is also the end of 'startxref', and none of those follows the line that is used: it is the last.
                int words = rest[..trailer].LastIndexOf("xref"u8);
                if (words >= 0 && new PdfParser(_d, null, begins + trailer + 7).ParseObject() is PdfDictionary names && fits(names))
                    return begins + words;
            }
            int name = stream ? rest.LastIndexOf("/XRef"u8) : -1;
            if (name < 0) return -1;
            // The object the name is in starts with two numbers and the word 'obj'.
            int word = rest[..name].LastIndexOf("obj"u8), start = word;
            for (int numbers = 0; numbers < 2 && start > 0; numbers++)
            {
                int digits = start;
                while (digits > 0 && PdfParser.IsWs(rest[digits - 1])) digits--;
                start = digits;
                while (start > 0 && rest[start - 1] is >= (byte)'0' and <= (byte)'9') start--;
                if (start == digits) return -1;
            }
            if (word < 0) return -1;
            var p = new PdfParser(_d, null, begins + start);
            p.ParseIndirect(out var value, withData: false);
            return value is PdfDictionary d && d["Type"] is PdfName { Value: "XRef" } && fits(d) ? begins + start : -1;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { return -1; }
    }
}
