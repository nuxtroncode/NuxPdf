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

    /// <summary>Reads the tables from the one a 'startxref' line names, or from that of a later save that lost its line.</summary>
    /// <param name="offset">Where the line says the table is.</param>
    /// <param name="after">Where the line ends.</param>
    private void ReadTablesOfTheLastSave(long offset, int after)
    {
        _laterSave = null;
        int begins = WhereALaterSaveBegins(after);
        if (begins < 0) { ReadTablesFrom(offset); return; }
        string lost = "Its table, which says which objects it changed, is missing or not whole.";
        int table = TableOfTheSaveAfter(begins, offset);
        if (table >= 0)
        {
            try
            {
                ReadTablesFrom(table);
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
        ReadTablesFrom(offset);
        int whole = 0;
        var rest = _d.AsSpan(begins);
        for (int next; (next = rest.IndexOf("endobj"u8)) >= 0; rest = rest[(next + 6)..]) whole++;
        _laterSave = (PdfWarningKind.LastSaveNotRead, Say($"The file was saved again after the save that is read, and the end of that later save is lost. It begins at byte {begins}. ") + lost
            + Say($" Whether all its objects are there cannot be told without the table, so the {whole} that are whole are not used: the document is shown as it was before that save."), begins);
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
        return p.StartsAnObject() && (p.Pos >= _d.Length || PdfParser.IsWs(_d[p.Pos]) || PdfParser.IsDelim(_d[p.Pos])) ? at : -1;
    }

    /// <summary>
    /// Where the table of the save that begins at a place is, when it is whole and names a certain table as the
    /// one before it; -1 otherwise. The last table or cross-reference stream is looked at and no other, so this
    /// takes no longer than what follows the place is long.
    /// </summary>
    private int TableOfTheSaveAfter(int begins, long before)
    {
        bool Continues(PdfDictionary d) => d.ContainsKey("Root") && d["Prev"] is PdfNumber prev && Placed(prev.AsLong) == before;
        var rest = _d.AsSpan(begins);
        try
        {
            int trailer = rest.LastIndexOf("trailer"u8);
            if (trailer >= 0)
            {
                // The word is also the end of 'startxref', and none of those follows the line that is used: it is the last.
                int table = rest[..trailer].LastIndexOf("xref"u8);
                if (table >= 0 && new PdfParser(_d, null, begins + trailer + 7).ParseObject() is PdfDictionary names && Continues(names))
                    return begins + table;
            }
            int stream = rest.LastIndexOf("/XRef"u8);
            if (stream < 0) return -1;
            // The object the name is in starts with two numbers and the word 'obj'.
            int word = rest[..stream].LastIndexOf("obj"u8), start = word;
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
            return value is PdfDictionary d && d["Type"] is PdfName { Value: "XRef" } && Continues(d) ? begins + start : -1;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { return -1; }
    }
}
