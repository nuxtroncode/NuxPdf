using System.Text;
using NuxPdf;
using NuxPdf.Objects;

/// <summary>
/// Damaged copies of PDF files, and one way to put a file through everything a program does with a file it was
/// given: open it, read it, change it, save it and open what was saved. The test suite makes a short run of it
/// and <c>tools/PdfFuzzer</c> a long one, so this file uses the public API only.
/// </summary>
internal static class DamagedPdfs
{
    // Words that mean something to a reader. Putting one where another stood damages the structure of a file,
    // where a changed byte mostly damages its data.
    private static readonly string[] Words =
    {
        "obj", "endobj", "stream", "endstream", "xref", "trailer", "startxref", "/Type", "/Pages", "/Page", "/Kids", "/Count",
        "/Parent", "/Length", "/Filter", "/FlateDecode", "/ASCIIHexDecode", "/ASCII85Decode", "/RunLengthDecode", "/LZWDecode",
        "/DecodeParms", "/Predictor", "/Columns", "/Colors", "/BitsPerComponent", "/W", "/Index", "/Prev", "/Size", "/XRefStm",
        "/N", "/First", "/Root", "/Info", "/Encrypt", "/ID", "/MediaBox", "/CropBox", "/Rotate", "/Contents", "/Annots", "/Resources",
        "/AcroForm", "/Fields", "/Metadata", "/Outlines", "/StructTreeRoot", "/ObjStm", "/XRef", "/Catalog", "/V", "/R", "/O", "/U",
        "/P", "/CF", "/StmF", "/StrF", "/CFM", "/AESV2", "/AESV3", "/Identity", "null", "true", "<<", ">>", "[", "]", "(", ")", "<", ">", " R",
    };

    // Numbers that sit on the edges of what the reader counts with.
    private static readonly string[] Numbers =
    {
        "0", "1", "-1", "2", "15", "16", "255", "65535", "65536", "2147483647", "2147483648", "4294967295", "4294967296",
        "9223372036854775807", "9223372036854775808", "99999999999999999999", "-2147483648", "-2147483600", "1e30", "0.5", "-0", "1.", "+", "-", ".",
    };

    private static int Find(byte[] data, string word, int from)
    {
        int at = data.AsSpan(Math.Min(from, data.Length)).IndexOf(Encoding.Latin1.GetBytes(word));
        return at < 0 ? -1 : at + from;
    }

    private static byte[] Splice(byte[] data, int start, int length, ReadOnlySpan<byte> with)
    {
        var result = new byte[data.Length - length + with.Length];
        data.AsSpan(0, start).CopyTo(result);
        with.CopyTo(result.AsSpan(start));
        data.AsSpan(start + length).CopyTo(result.AsSpan(start + with.Length));
        return result;
    }

    /// <summary>The places where an object starts ("12 0 obj") and where it ends, after its "endobj".</summary>
    private static List<(int Start, int End)> Objects(byte[] data)
    {
        var found = new List<(int, int)>();
        int at = 0;
        while ((at = Find(data, " obj", at)) >= 0)
        {
            int start = at;
            while (start > 0 && data[start - 1] is (>= (byte)'0' and <= (byte)'9') or (byte)' ') start--;
            int end = Find(data, "endobj", at);
            if (end < 0) break;
            found.Add((start, end + 6));
            at = end + 6;
        }
        return found;
    }

    /// <summary>The digits of one number somewhere in the file, or (-1, 0) when a few tries find none.</summary>
    private static (int Start, int Length) ANumber(byte[] data, Random rng)
    {
        for (int tries = 0; tries < 200; tries++)
        {
            int i = rng.Next(data.Length);
            if (data[i] is < (byte)'0' or > (byte)'9') continue;
            int start = i, end = i + 1;
            while (start > 0 && data[start - 1] is >= (byte)'0' and <= (byte)'9') start--;
            while (end < data.Length && data[end] is >= (byte)'0' and <= (byte)'9') end++;
            return (start, end - start);
        }
        return (-1, 0);
    }

    /// <summary>One damaged copy of a file. The same random numbers give the same copy.</summary>
    public static byte[] Damage(byte[] original, Random rng)
    {
        var data = (byte[])original.Clone();
        switch (rng.Next(13))
        {
            case 0: // cut off
                return data[..rng.Next(1, data.Length)];
            case 1: // bytes changed
                for (int k = rng.Next(1, 10); k > 0; k--) data[rng.Next(data.Length)] = (byte)rng.Next(256);
                return data;
            case 2: // digits changed: lengths, counts, offsets, object numbers
                for (int k = rng.Next(1, 6); k > 0; k--)
                {
                    var (start, length) = ANumber(data, rng);
                    if (start >= 0) data[start + rng.Next(length)] = (byte)('0' + rng.Next(10));
                }
                return data;
            case 3: // a piece deleted
            {
                int start = rng.Next(data.Length), length = Math.Min(rng.Next(1, 400), data.Length - start);
                return Splice(data, start, length, default);
            }
            case 4: // a piece of the file put in a second time, somewhere else
            {
                int start = rng.Next(data.Length), length = Math.Min(rng.Next(1, 400), data.Length - start);
                return Splice(data, rng.Next(data.Length), 0, data.AsSpan(start, length));
            }
            case 5: // random bytes put in
            {
                var junk = new byte[rng.Next(1, 64)];
                rng.NextBytes(junk);
                return Splice(data, rng.Next(data.Length), 0, junk);
            }
            case 6: // a run of one extreme byte
            {
                int start = rng.Next(data.Length), length = Math.Min(rng.Next(1, 16), data.Length - start);
                byte value = rng.Next(3) switch { 0 => (byte)0, 1 => (byte)0xFF, _ => (byte)'9' };
                data.AsSpan(start, length).Fill(value);
                return data;
            }
            case 7: // two pieces swapped
            {
                int a = rng.Next(data.Length), b = rng.Next(data.Length), length = Math.Min(rng.Next(1, 64), data.Length - Math.Max(a, b));
                for (int i = 0; i < length; i++) (data[a + i], data[b + i]) = (data[b + i], data[a + i]);
                return data;
            }
            case 8: // two objects swapped, each with its number: the cross-reference table then names the wrong places
            {
                var objects = Objects(data);
                if (objects.Count < 2) goto case 1;
                var first = objects[rng.Next(objects.Count)];
                var second = objects[rng.Next(objects.Count)];
                if (first.Start > second.Start) (first, second) = (second, first);
                if (first.End > second.Start) goto case 1;
                using var swapped = new MemoryStream(data.Length);
                swapped.Write(data, 0, first.Start);
                swapped.Write(data, second.Start, second.End - second.Start);
                swapped.Write(data, first.End, second.Start - first.End);
                swapped.Write(data, first.Start, first.End - first.Start);
                swapped.Write(data, second.End, data.Length - second.End);
                return swapped.ToArray();
            }
            case 9: // one word of the format in the place of another
            {
                string from = Words[rng.Next(Words.Length)], to = Words[rng.Next(Words.Length)];
                int at = Find(data, from, rng.Next(data.Length));
                if (at < 0) at = Find(data, from, 0);
                if (at < 0) goto case 1;
                return Splice(data, at, from.Length, Encoding.Latin1.GetBytes(to));
            }
            case 10: // a number replaced by one from the edges
            {
                var (start, length) = ANumber(data, rng);
                if (start < 0) goto case 1;
                return Splice(data, start, length, Encoding.Latin1.GetBytes(Numbers[rng.Next(Numbers.Length)]));
            }
            case 11: // damage inside the XMP packet, where the file has one in the clear
            {
                int start = Find(data, "<?xpacket begin", 0), end = start < 0 ? -1 : Find(data, "<?xpacket end", start);
                if (start < 0 || end < 0) goto case 1;
                string[] markup = { "<", ">", "&", "\"", "'", "/>", "</", "<!--", "-->", "<![CDATA[", "]]>", "<?", "?>", "xmlns:", "rdf:", "&#x0;", "&lt;", "<!DOCTYPE x>", "￾" };
                for (int k = rng.Next(1, 4); k > 0; k--)
                {
                    int at = rng.Next(start, end);
                    if (rng.Next(2) == 0) data[at] = (byte)rng.Next(256);
                    else
                    {
                        var with = Encoding.UTF8.GetBytes(markup[rng.Next(markup.Length)]);
                        data = Splice(data, at, Math.Min(rng.Next(0, 4), data.Length - at), with);
                        end += with.Length;
                    }
                }
                return data;
            }
            default: // the end of the file, where the table and the trailer are
            {
                int from = Math.Max(0, data.Length - 600);
                for (int k = rng.Next(1, 6); k > 0; k--) data[rng.Next(from, data.Length)] = (byte)rng.Next(256);
                return data;
            }
        }
    }

    /// <summary>
    /// A file with what reading text goes through, all of it plain, so that damage reaches it: the operators that show text, maps and
    /// encodings of fonts, a form in a form, an annotation, a layer that is off, tags, and text that stands in place of what is drawn.
    /// </summary>
    public static byte[] ToRead()
    {
        static string Stream(string entries, string data) => $"<<{entries} /Length {data.Length}>>\nstream\n{data}\nendstream";
        string[] objects =
        [
            "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [12 0 R] /D <</OFF [12 0 R]>>>> /MarkInfo <</Marked true>> /StructTreeRoot 13 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Rotate 90 /StructParents 0 /Contents [5 0 R 6 0 R] /Annots [15 0 R] /Resources <</Font <</F 7 0 R /G 8 0 R /J 10 0 R>> /XObject <</X 11 0 R>> /Properties <</L 12 0 R>>>>>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 6 0 R /Resources <</Font <</F 7 0 R /J 10 0 R>> /XObject <</X 11 0 R>>>>>>",
            Stream("", "/P <</MCID 0>> BDC BT /F 12 Tf 14 TL 72 700 Td (Words \\(one\\)) Tj T* [(Se) 20 (ven) -300 (and \\101)] TJ 1 2 (next line) \" (last) ' ET EMC /P <</MCID 1>> BDC BT /G 9 Tf 1 0 0 1 72 600 Tm <000100020003> Tj 2 Ts 80 Tz <0004> Tj ET EMC"),
            Stream("", "/Span <</ActualText (ck)>> BDC BT /F 12 Tf 72 500 Td (k-) Tj ET EMC /OC /L BDC BT /F 9 Tf (hidden) Tj ET EMC q 0.5 0 0 0.5 100 100 cm /X Do Q BT /J 10 Tf 72 400 Td <93FA967B41> Tj ET q 9 0 0 9 0 0 cm BI /W 2 /H 1 /BPC 8 /CS /G ID ab EI Q"),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding <</Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [65 /Adieresis /uni0041]>>>>",
            "<</Type /Font /Subtype /Type0 /BaseFont /ABCDEF+Some /Encoding /Identity-H /ToUnicode 9 0 R /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /ABCDEF+Some /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /DW 500 /W [1 [600 700] 3 9 800] /FontDescriptor 14 0 R>>]>>",
            Stream("", "/CIDInit /ProcSet findresource begin begincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange 2 beginbfchar <0001> <0041> <0002> <D835DD38> endbfchar 2 beginbfrange <0003> <0005> <0061> <0006> <0007> [<0066> <FB01>] endbfrange endcmap"),
            "<</Type /Font /Subtype /Type0 /BaseFont /Other /Encoding /90ms-RKSJ-H /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /Other /CIDSystemInfo <</Registry (Adobe) /Ordering (Japan1) /Supplement 2>> /FontDescriptor 14 0 R>>]>>",
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 50] /Matrix [1 0 0 1 5 5] /Resources <</Font <</F 7 0 R>>>>", "BT /F 12 Tf 10 10 Td (In a form) Tj ET"),
            "<</Type /OCG /Name (Off)>>",
            "<</Type /StructTreeRoot /K [<</Type /StructElem /S /P /P 13 0 R /Pg 3 0 R /K 1>> <</Type /StructElem /S /P /P 13 0 R /Pg 3 0 R /K [0]>>]>>",
            "<</Type /FontDescriptor /FontName /Other /Flags 4 /FontBBox [0 -200 1000 900] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 700 /StemV 80>>",
            "<</Type /Annot /Subtype /Stamp /Rect [100 300 300 350] /AP <</N 11 0 R>>>>",
        ];
        return Written(objects);
    }

    /// <summary>A file with what makes reading text harder: fonts that do not explain their letters, glyph numbers that no font has, letters from right to left with marks, text in place of a drawing.</summary>
    public static byte[] ToReadMore()
    {
        static string Stream(string entries, string data) => $"<<{entries} /Length {data.Length}>>\nstream\n{data}\nendstream";
        static string Two(params int[] all) => string.Concat(all.Select(one => $"{(char)(one >> 8)}{(char)(one & 255)}"));
        // A table of characters for A and b, and for the codes 1 and 2 of a font for signs.
        string first = Two(4, 32, 0, 4, 0, 0, 0, 98, 0xFFFF, 0, 65, 0xFFFF, 0x10000 - 60, 1, 0, 0), second = Two(4, 32, 0, 4, 0, 0, 0, 0xF002, 0xFFFF, 0, 0xF001, 0xFFFF, 0x1004, 1, 0, 0);
        string cmap = Two(0, 2, 3, 1, 0, 20, 3, 0, 0, 52) + first + second, trueType = "\0\u0001\0\0" + Two(1, 0, 0, 0) + "cmap" + Two(0, 0, 0, 28, 0, cmap.Length) + cmap;
        string[] objects =
        [
            "<</Type /Catalog /Pages 2 0 R /Lang (he-IL) /OCProperties <</OCGs [13 0 R] /D <</OFF [13 0 R]>>>> /MarkInfo <</Marked true>> /StructTreeRoot 14 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /StructParents 0 /Contents 5 0 R /Annots [<</Type /Annot /Subtype /Stamp /OC 13 0 R /Rect [100 300 300 350] /AP <</N 15 0 R>>>>] /Resources 6 0 R>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 5 0 R /Resources 6 0 R>>",
            Stream("", "/P <</MCID 0>> BDC BT /H 12 Tf 72 700 Td [(\\(DCBA\\) 12)] TJ ET EMC /P <</MCID 1>> BDC BT /H 12 Tf 150 700 Td (abc) Tj ET EMC /P <</MCID 2>> BDC BT /H 12 Tf 180 700 Td [(BA) 300 (M) -300 (C, 5%)] TJ ET EMC "
                + "BT /C 12 Tf 72 650 Td <00410042FFFF> Tj /W 12 Tf 60 0 Td (\\001\\002\\247 ) Tj /S gs 60 0 Td (state) Tj ET "
                + "/Span <</ActualText (Drawn)>> BDC 72 600 50 12 re 72 600 m 90 610 l f EMC BT /J 12 Tf 72 550 Td <88619061> Tj /K 12 Tf 60 0 Td <D6D08130B63041> Tj /R 12 Tf 60 0 Td (ABC) Tj ET BT /P 12 Tf 72 500 Td (\\001\\002\\003\\004\\005) Tj ET"),
            "<</Font <</H 7 0 R /C 8 0 R /W 11 0 R /J 16 0 R /K 17 0 R /R 18 0 R /P 20 0 R>> /ExtGState <</S <</Font [18 0 R 12]>>>> /Properties <</L 13 0 R>>>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding /ToUnicode 12 0 R>>",
            "<</Type /Font /Subtype /Type0 /BaseFont /Some /Encoding 9 0 R /DescendantFonts [<</Type /Font /Subtype /CIDFontType2 /BaseFont /Some /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /CIDToGIDMap 10 0 R /W [0 [500] 65 70 600] /FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags 4 /FontFile2 19 0 R>>>>]>>",
            Stream("", "begincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange 2 begincidrange <0000> <00FF> 0 <0100> <FFFF> 2000000000 endcidrange endcmap"),
            Stream("", new string('\0', 130) + Two(5, 6)),
            "<</Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Signs /FontDescriptor <</Type /FontDescriptor /FontName /Signs /Flags 4 /MissingWidth 600 /FontFile2 19 0 R>>>>",
            Stream("", "begincmap 2 beginbfrange <0041> <0044> <05D0> <0061> <0063> <0061> endbfrange 1 beginbfchar <4D> <05B8> endbfchar endcmap"),
            "<</Type /OCG /Name (Off)>>",
            "<</Type /StructTreeRoot /K [<</Type /StructElem /S /P /P 14 0 R /Pg 3 0 R /K [2 1 0]>>]>>",
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 50] /Resources 6 0 R", "BT /R 12 Tf 10 10 Td (Stamp) Tj ET"),
            "<</Type /Font /Subtype /Type0 /BaseFont /Other /Encoding /KSC-Johab-H /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /Other /CIDSystemInfo <</Registry (Adobe) /Ordering (Korea1) /Supplement 1>>>>]>>",
            "<</Type /Font /Subtype /Type0 /BaseFont /Other /Encoding /GBK2K-H /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /Other /CIDSystemInfo <</Registry (Adobe) /Ordering (GB1) /Supplement 4>>>>]>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 65 /LastChar 67 /Widths [667 667 722]>>",
            Stream("", trueType),
            "<</Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Named /FirstChar 1 /LastChar 5 /Widths [600 300 600 600 600] /FontDescriptor <</Type /FontDescriptor /FontName /Named /Flags 4 /FontFile3 21 0 R>>>>",
            // Five glyphs with their names: A, space, alpha, uni0416 and one that says nothing.
            Stream("/Subtype /Type1C /Filter /ASCIIHexDecode", "010004010001010105536F6D6500010101131D0000003F0F1D0000004A101D000000511100030101060D13616C706861756E69303431367363726F6C6C0000000022000101870188018900050102030405000601010203040506070E0E0E0E0E0E>"),
        ];
        return Written(objects);
    }

    private static byte[] Written(string[] objects)
    {
        var file = new StringBuilder("%PDF-1.7\n");
        var table = new StringBuilder($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        for (int i = 0; i < objects.Length; i++)
        {
            table.Append(file.Length.ToString("D10")).Append(" 00000 n \n");
            file.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int start = file.Length;
        return Encoding.Latin1.GetBytes(file.Append(table).Append($"trailer\n<</Size {objects.Length + 1} /Root 1 0 R>>\nstartxref\n{start}\n%%EOF\n").ToString());
    }

    /// <summary>The owner password of an asset, or nothing where it needs none.</summary>
    public static string PasswordOf(string asset) => !asset.StartsWith("enc-", StringComparison.Ordinal) ? ""
        : asset.Contains("-long-passwords", StringComparison.Ordinal) ? string.Concat(Enumerable.Repeat("0123456789", 20)) : "owner";

    /// <summary>The exceptions that opening, reading and saving a PDF file are documented to throw.</summary>
    public static bool IsDocumented(Exception e) => e is PdfFormatException or PdfPasswordException or PdfNotSupportedException;

    /// <summary>What became of one file.</summary>
    /// <param name="Refused">The documented exception that stopped it, or null when everything was done.</param>
    /// <param name="Warnings">The warnings of the document, as they stood when it ended.</param>
    /// <param name="Reopened">True when what was saved was opened again.</param>
    public sealed record Outcome(Exception? Refused, IReadOnlyList<PdfWarning> Warnings, bool Reopened);

    private static readonly PdfFont Stamp = new(PdfFontFace.Helvetica, 9);

    /// <summary>
    /// Opens the file and does with it what a program might: reads every page and its content, the document
    /// information and the form, changes something, copies the pages into another document, saves, and opens
    /// what was saved. A documented exception ends it and is returned. Any other exception is a defect of the
    /// library and is not caught here.
    /// </summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="password">The password to open it with.</param>
    /// <param name="strict">Whether to open it with <see cref="PdfOpenOptions.Strict"/>.</param>
    /// <param name="variant">0 to 3: what is changed before the file is saved.</param>
    public static Outcome Exercise(byte[] data, string password, bool strict, int variant)
    {
        PdfDocument? doc = null;
        bool reopened = false;
        IEnumerable<PdfWarning> ofParts = [];
        try
        {
            doc = strict
                ? PdfDocument.Open(data, new PdfOpenOptions { Password = password, Strict = true })
                : PdfDocument.Open(data, password);
            foreach (var page in doc.Pages)
            {
                _ = page.Width; _ = page.Height; _ = page.Rotation; _ = page.Size;
                var contents = page.Dictionary.Get("Contents");
                if (contents is PdfStream one) _ = one.Decode();
                else if (contents is PdfArray several)
                    foreach (var item in several.Items)
                        if (item.Resolve() is PdfStream part) _ = part.Decode();
                // The text of a page of a file. What comes of it holds together: each word and each line has a place.
                if (doc.Security.Permissions.HasFlag(PdfPermissions.CopyContent) || doc.Security.HasOwnerAccess) CheckText(page.ReadText());
            }
            var info = doc.Info;
            _ = info.Title; _ = info.Author; _ = info.Subject; _ = info.Keywords; _ = info.Creator; _ = info.Producer;
            _ = info.CreationDate; _ = info.ModificationDate; _ = doc.Language; _ = doc.PrintScaling;
            if (doc.Form is { } form)
            {
                foreach (var field in form.Fields)
                {
                    _ = field.Name; _ = field.Value; _ = field.Type; _ = field.IsReadOnly;
                    if (variant >= 1 && field.Type == PdfFieldType.Text) field.SetValue("Fuzz value\nsecond line");
                    if (variant >= 1 && field.Type == PdfFieldType.CheckBox) field.SetChecked(true);
                }
                if (variant == 2) form.Flatten();
            }
            // The comments: read, answered and joined by one more, or removed.
            foreach (var page in doc.Pages.Take(20))
            {
                foreach (var comment in page.Comments)
                {
                    foreach (var one in comment.Replies.Prepend(comment)) _ = (one.Kind, one.Text, one.Author, one.Date, one.Color, one.Prints, one.Status, one.Areas.Count);
                    if (variant == 1) comment.Reply("fuzz", "fuzz", PdfCommentStatus.Accepted);
                    if (variant == 2) comment.Remove();
                }
                if (variant == 3) page.AddComment(new PdfRect(10, 10, 60, 20), new PdfComment(PdfCommentKind.Highlight, "fuzz"));
                if (variant == 2 && page.Comments.Count > 0) throw new InvalidOperationException("A comment that was removed is still there.");
            }
            if (variant >= 1)
                foreach (var page in doc.Pages.Take(5))
                {
                    using var g = page.CreateGraphics(variant == 3 ? PdfContentLayer.Under : PdfContentLayer.Over);
                    g.DrawString("stamp", Stamp, PdfColor.Red, 10, 10);
                }
            // The XMP metadata is brought up to date with what was changed here.
            if (variant == 1) { info.Title = "Changed <title> & more"; info.Author = null; info.CreationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero); }
            // Without owner access a document can be read, not copied or saved.
            if (doc.Security.HasOwnerAccess)
            {
                var merged = new PdfDocument();
                // Pages of a protected file are saved without protection only when that is asked for (NUXPDF-81).
                merged.Security.RemoveEncryption();
                merged.ImportPages(doc, new PdfImportOptions { AttachedFiles = variant >= 2, OutlineTitle = variant == 3 ? "Part" : null });
                // What describes the pages comes in parts too, and goes with them.
                if (variant is 1 or 3)
                {
                    for (int page = Math.Min(3, doc.Pages.Count) - 1; page >= 0; page--) merged.ImportPages(doc, page, 1);
                    if (merged.Pages.Count > 1) merged.RemovePage(merged.Pages.Count / 2);
                }
                // A document without pages is not saved: one that was opened without any is given a page here.
                if (doc.Pages.Count == 0) { merged.AddPage(); doc.AddPage(); }
                var copied = merged.ToArray();
                // What of a list of resources goes with some of the pages is asked by the document they come into.
                ofParts = merged.Warnings.Where(warning => warning.Kind == PdfWarningKind.StreamNotDecoded);
                // Removing a page makes saving walk the outline, the form, the tags and every other object.
                if (variant == 3 && doc.Pages.Count > 1) doc.RemovePage(doc.Pages.Count - 1);
                // A protected file keeps its protection when it is saved; variant 2 takes it off.
                if (variant == 2) doc.Security.RemoveEncryption();
                var saved = doc.ToArray();
                foreach (var warning in doc.Warnings)
                    if (string.IsNullOrWhiteSpace(warning.Message) || warning.ToString() != warning.Message) throw new InvalidOperationException("A warning without a message.");
                CheckWritten(copied, "The document that the pages were copied into", merged.Pages.Count);
                CheckWritten(saved, "The document that was saved", doc.Pages.Count, password);
                reopened = true;
            }
            return new Outcome(null, [.. doc.Warnings, .. ofParts], reopened);
        }
        catch (Exception e) when (IsDocumented(e))
        {
            return new Outcome(e, doc?.Warnings ?? Array.Empty<PdfWarning>(), reopened);
        }
    }

    private static void CheckText(PdfPageText text)
    {
        static bool Bad(PdfRect area) => !double.IsFinite(area.X + area.Y + area.Width + area.Height) || area.Width < 0 || area.Height < 0;
        foreach (var line in text.Lines)
        {
            if (line.Words.Count == 0 || Bad(line.Area)) throw new InvalidOperationException("A line without words, or without a place.");
            foreach (var word in line.Words)
                if (word.Text.Length == 0 || Bad(word.Area)) throw new InvalidOperationException($"The word \"{word.Text}\" has the place {word.Area}.");
        }
        if (text.Lines.Count == 0) return;
        string first = text.Lines[0].Words[0].Text;
        if (!string.IsNullOrWhiteSpace(first) && text.Find(first, matchCase: true).Count == 0) throw new InvalidOperationException($"The first word, \"{first}\", is not found.");
    }

    /// <summary>
    /// What this library wrote is a file of its own making, whatever went in. It opens again and is saved again
    /// without an exception, it has every page the document had, and nothing about how it is built needs repair.
    /// Two things can still be wrong with it, because saving copies them as they are: the data of a stream, and
    /// XMP metadata that cannot be read. A failure here is a defect of the library, so it is thrown as an
    /// exception that is not documented.
    /// </summary>
    /// <param name="written">The file that was written.</param>
    /// <param name="what">What it is, as a message starts with it.</param>
    /// <param name="pages">How many pages the document had when it was written.</param>
    /// <param name="password">The password the document was opened with: a file that was protected is saved protected.</param>
    private static void CheckWritten(byte[] written, string what, int pages, string password = "")
    {
        PdfDocument again;
        try
        {
            again = PdfDocument.Open(written, password);
            foreach (var page in again.Pages) _ = page.Width;
            _ = again.ToArray();
        }
        catch (Exception e) { throw new InvalidOperationException($"{what} could not be opened and saved again: {e.GetType().Name}: {e.Message}", e); }
        if (again.Pages.Count != pages)
            throw new InvalidOperationException($"{what} has {again.Pages.Count} pages when it is opened again, and the document had {pages} when it was written.");
        foreach (var warning in again.Warnings)
            if (warning.Kind is not (PdfWarningKind.StreamNotDecoded or PdfWarningKind.MetadataNotUpdated))
                throw new InvalidOperationException($"{what} needs repair itself when it is opened again: {warning.Kind}: {warning.Message}");
    }

    /// <summary>
    /// Checks that the two ways of opening agree on one file: strict mode refuses exactly the files that the
    /// default mode has repairs to tell of. Returns what is wrong, or null.
    /// </summary>
    public static string? Disagreement(Outcome lenient, Outcome strict)
    {
        // Notes about a sound file, or about what was drawn, are listed in strict mode too, and refuse nothing.
        var repairs = lenient.Warnings.Where(one => one.IsRepair).ToList();
        if (lenient.Refused is null && repairs.Count == 0 && strict.Refused is not null)
            return $"Strict mode refused a file that the default mode read without a warning: {strict.Refused.GetType().Name}: {strict.Refused.Message}";
        if (lenient.Refused is null && repairs.Count > 0 && strict.Refused is not PdfFormatException)
            return $"The default mode gave {repairs.Count} warnings, the first being \"{repairs[0].Message}\", and strict mode did not refuse the file.";
        if (lenient.Refused is not null && strict.Refused is null)
            return $"The default mode refused a file that strict mode read: {lenient.Refused.GetType().Name}: {lenient.Refused.Message}";
        return null;
    }
}
