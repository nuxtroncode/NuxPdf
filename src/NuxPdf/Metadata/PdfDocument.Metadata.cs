using System.Xml;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // An XMP packet is a few thousand bytes. One that expands far beyond that is not read.
    private const long XmpPacketLimit = 64 * 1024 * 1024;

    // The entries of the document information that XMP has a property for. The modification date is not among
    // them: it is not compared, because every save writes it.
    private static readonly (string Key, XmpPacket.Property Property, bool IsDate)[] InformationInXmp =
    {
        ("Title", XmpPacket.Title, false),
        ("Author", XmpPacket.Creator, false),
        ("Subject", XmpPacket.Description, false),
        ("Keywords", XmpPacket.Keywords, false),
        ("Producer", XmpPacket.Producer, false),
        ("Creator", XmpPacket.CreatorTool, false),
        ("CreationDate", XmpPacket.CreateDate, true),
    };

    // What the document information said when the file was opened or, after a save that changed the XMP, at that
    // save. Saving compares with it to see what was changed since, by whichever way: through Info, or in the
    // dictionary itself. Null for a document made here.
    private readonly Dictionary<string, string?>? _informationAsOpened;

    // The modification date in the document information of the file that was opened, as text. A reproducible save
    // leaves the dates of the packet as the file has them while the document information still says this.
    private string? _modificationDateAsOpened;
    // The packet of an opened file as the first save found it, and the document information it was in step with.
    // A reproducible save makes its packet from these, so what an earlier save stamped in the packet is not in it.
    private (PdfObject? Packet, Dictionary<string, string?> Information)? _metadataBefore;
    // The packet the last save put in the catalog: while the catalog still names it, nobody else replaced it.
    private PdfObject? _metadataWritten = PdfNull.Instance;

    // Whether a save has changed the keywords in the packet, and so has taken the old ones out of its subjects.
    private bool _keywordsWereSaved;

    private Dictionary<string, string?> ReadInformation()
    {
        var info = OwnTrailer.GetDict("Info");
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, _, _) in InformationInXmp) values[key] = info?.GetText(key);
        return values;
    }

    /// <summary>
    /// Reports what is wrong with the document information of the file that was opened: something that is no
    /// dictionary where the information should be, and dates that cannot be read.
    /// </summary>
    private void CheckInformation()
    {
        var named = OwnTrailer["Info"];
        if (named is null) return;
        // A stream is none either (NUXPDF-119): a date that is set would go into its dictionary, which is not
        // encrypted where it is the cross-reference stream of a protected file, and would be read back as noise.
        var info = OwnTrailer.Get("Info") as PdfDictionary;
        if (info is null)
        {
            // A reference to an object the file does not have is null by the rules of the format, and so is
            // no information: that is not damage. An object that could not be read was reported when it was.
            if (OwnTrailer.Get("Info") is not { } other) return;
            _log.Add(PdfWarningKind.TrailerRepaired,
                PdfWarningLog.Say($"The trailer of the file names as the document information (/Info) {(named is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}, which is ") : "")}{KindOf(other)}, not a dictionary. The document was opened as one that has no document information: no title, author or dates."),
                NumberOf(named));
            // The document is one without information from here on, and is saved as one.
            OwnTrailer.Remove("Info");
            return;
        }
        // NUXPDF-199. A wrong digit in the trailer can lead to a bookmark, which has a title as the information has:
        // that title was shown as the title of the document, and saving took the bookmark out of the bookmarks. A
        // bookmark names the list it is in, which no document information does, and is the first or the last of
        // that list or names the bookmark before or after it.
        if (info["Parent"] != null && info.Get("Parent") is PdfDictionary list
            && (info.ContainsKey("Next") || info.ContainsKey("Prev") || ReferenceEquals(list.Get("First"), info) || ReferenceEquals(list.Get("Last"), info)))
        {
            _log.Add(PdfWarningKind.TrailerRepaired,
                PdfWarningLog.Say($"The trailer of the file names as the document information (/Info) {(named is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}, which is ") : "")}a bookmark: it names the list of bookmarks it is in (/Parent). The document was opened as one that has no document information: no title, author or dates. The bookmark stays a bookmark."),
                NumberOf(named));
            Trailer.Remove("Info");
            return;
        }
        foreach (var (key, what) in new[] { ("CreationDate", "creation date"), ("ModDate", "modification date") })
        {
            if (info.Get(key) is not { } value) continue;
            string? text = (value as PdfString)?.ToText();
            if (text != null && PdfDocumentInfo.ParseDate(text) != null) continue;
            // What stands there is not quoted: a file may be protected, and a program may log its warnings.
            _log.Add(PdfWarningKind.ObjectRepaired,
                PdfWarningLog.Say($"The {what} in the document information of the file (/{key}) is {KindOf(value)}, which is not a date as a PDF file writes one, D:20240131120000 for example. It was left out: the document is opened without a {what}, and is saved without it."),
                NumberOf(named));
            // Left out of the document, as the message says, so that the file that is saved needs no repair.
            info.Remove(key);
        }
    }

    private Dictionary<string, string?> ReadInformationAsOpened()
    {
        // Objects are read when they are first needed, and this is the first time for the document information.
        // A file whose information is damaged still opens: the reader gives null for what it cannot read and
        // reports it, and the file then counts as having had none.
        try
        {
            CheckInformation();
            _modificationDateAsOpened = OwnTrailer.GetDict("Info")?.GetText("ModDate");
            return ReadInformation();
        }
        // The information is in an object stream that is packed in a way NuxPdf cannot unpack. The file opens
        // all the same, so that its pages can be read. Nothing is hidden by that: asking for the information,
        // or saving, reads the object again and throws this exception again.
        catch (PdfNotSupportedException)
        {
            var none = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (key, _, _) in InformationInXmp) none[key] = null;
            return none;
        }
    }

    // The values for a packet that is made from the document information alone.
    private IEnumerable<(XmpPacket.Property, string)> InformationForXmp(DateTimeOffset? written)
    {
        var values = ReadInformation();
        foreach (var (key, property, isDate) in InformationInXmp)
        {
            if (values[key] is not { } value) continue;
            if (!isDate) yield return (property, value);
            else if (PdfDocumentInfo.ParseDate(value) is { } date) yield return (property, XmpPacket.Date(date));
        }
        if (written is not { } modified) yield break;
        yield return (XmpPacket.ModifyDate, XmpPacket.Date(modified));
        yield return (XmpPacket.MetadataDate, XmpPacket.Date(modified));
    }

    private static PdfRef MetadataStream(PdfDictionary? previous, byte[] packet, bool sayItIsMetadata = true)
    {
        // Written without a filter, so that a program that looks through a file for its XMP finds it. Not so a large packet
        // that the file had compressed: a small file would become one of many megabytes.
        bool compress = packet.Length > 1 << 20 && previous?.Get("Filter") is PdfName or PdfArray { Count: > 0 };
        var dict = previous is null ? new PdfDictionary() : new PdfDictionary(previous);
        foreach (string key in new[] { "Filter", "DecodeParms", "DL", "Length" }) dict.Remove(key);
        if (sayItIsMetadata) dict.Set("Type", "Metadata");
        dict.Set("Subtype", "XML");
        // Writing sets it too. It is set here already, so that the entries have the same order after a save that failed before
        // it came to this stream: a locked form is saved only if every object is what the file gives (RequireOnlyFilled).
        var stream = PdfStream.Create(packet, compress, dict);
        dict.Set("Length", (long)stream.RawData.Length);
        return new PdfRef(stream);
    }

    /// <summary>
    /// Writes the modification date and keeps the XMP metadata in step with the document information.
    /// <see cref="PdfDocumentInfo"/> says what that means for a file that was opened.
    /// </summary>
    private void WriteMetadata()
    {
        // The modification date is the one that was set through Info, or else the time of saving. It goes into
        // the document information, where the document has some, and into the XMP, so that the two agree. A
        // reproducible file has no time of saving: there a date that was not set is not written, and the dates of
        // a file that was opened stay as they are, in both.
        // Save has left out the dates NuxPdf stamped, so the one in the document information then is the caller's
        // or the file's, or none.
        DateTimeOffset? modified;
        if (Reproducible) modified = Info.ModificationDate;
        else
        {
            modified = _savingAt ?? DateTimeOffset.Now;
            if (Info.ModificationDateIsSet && Info.ModificationDate is { } set) modified = set;
            else if (OwnTrailer.Get("Info") is not null) Info.StampModificationDate(modified.Value);
        }

        if (_informationAsOpened is not null) WarnOfXfa(_informationAsOpened);
        if (_informationAsOpened is null)
        {
            // A document made here: its packet is made anew from the document information on every save. One that the
            // program put in the catalog itself is left as it is: it says what the program wants said. Only the two entries
            // without which it is no metadata to other programs (ISO 32000-1, 14.3.2) are added to a stream made without them.
            if (!ReferenceEquals(OwnCatalog["Metadata"], _metadataWritten) && OwnCatalog.Get("Metadata") is PdfStream given)
            {
                if (given.Origin is null && !given.Dictionary.ContainsKey("Type"))
                {
                    given.Dictionary.Set("Type", "Metadata");
                    if (!given.Dictionary.ContainsKey("Subtype")) given.Dictionary.Set("Subtype", "XML");
                }
                return;
            }
            OwnCatalog["Metadata"] = _metadataWritten = MetadataStream(null, XmpPacket.Create(InformationForXmp(modified), MoreMetadata()));
            return;
        }
        var named = OwnCatalog["Metadata"];
        _metadataBefore ??= (named, new Dictionary<string, string?>(_informationAsOpened, StringComparer.Ordinal));
        bool fromTheFile = Reproducible && (ReferenceEquals(named, _metadataWritten) || ReferenceEquals(named, _metadataBefore.Value.Packet));
        if ((fromTheFile ? _metadataBefore.Value.Packet : named)?.Resolve() is not PdfStream stream)
        {
            // A file without metadata gets some for what AddMetadata gave, which has no other place.
            if (_moreMetadata.Count > 0) OwnCatalog["Metadata"] = _metadataWritten = MetadataStream(null, XmpPacket.Create(InformationForXmp(modified), MoreMetadata()));
            return;
        }

        // What was changed since the packet and the document information were last in step. A value that was not
        // changed is not touched, also when the packet says something else than the document information.
        var before = fromTheFile ? _metadataBefore.Value.Information : _informationAsOpened;
        var current = ReadInformation();
        var changes = new List<(XmpPacket.Property, string?, string?)>();
        var changed = new List<string>();
        foreach (var (key, property, isDate) in InformationInXmp)
        {
            string? value = current[key];
            // A value that was cleared goes from the packet too when only the packet had it.
            if (before[key] == value && !(value is null && Info.WasCleared(key))) continue;
            if (isDate && value != null)
            {
                // Something that is not a date was put in the dictionary itself: the packet keeps what it has.
                if (PdfDocumentInfo.ParseDate(value) is not { } date) continue;
                value = XmpPacket.Date(date);
            }
            changes.Add((property, value, before[key]));
            foreach (var early in XmpPacket.EarlyNames(property)) changes.Add((early, null, null));
            changed.Add(key);
        }
        // Both dates of the packet follow the modification date. Without the option that is the time of this save
        // or the date that was set. With it, the packet as the file had it keeps its dates, whatever their form,
        // while the document information says the date the file had; a date that was set or cleared since goes in
        // both, and one that was left out of the document information is taken out of the packet.
        string? dates = modified is { } stamp ? XmpPacket.Date(stamp) : null;
        if (!Reproducible || OwnTrailer.GetDict("Info")?.GetText("ModDate") != _modificationDateAsOpened)
        {
            changes.Add((XmpPacket.ModifyDate, dates, null));
            changes.Add((XmpPacket.MetadataDate, dates, null));
        }

        if (Info.ModificationDateWasGiven)
            foreach (var early in XmpPacket.EarlyNames(XmpPacket.ModifyDate)) changes.Add((early, null, null));

        foreach (var (uri, prefix, values) in _moreMetadata)
            foreach (var (name, value) in values) changes.Add((new(uri, prefix, name, XmpPacket.Form.Text), value, null));

        byte[]? packet = null;
        string reason = "It is not well-formed XML with RDF in it, or it is written in a way that NuxPdf leaves alone: with a document type declaration, with elements nested more than 100 deep, or in another encoding than its XML declaration names.";
        Exception? cause = null;
        byte[]? had = null;
        int longest = changed.Select(key => current[key] is { } value ? PdfString.FromText(value).Bytes.Length : 0).DefaultIfEmpty().Max();
        bool titleOut = changed.Contains("Title") && string.IsNullOrWhiteSpace(current["Title"]);
        try
        {
            had = Filters.Decode(stream, DecodeLimit.Here(stream, XmpPacketLimit), _log);
            packet = XmpPacket.Update(had, changes, current["Keywords"], fromTheFile || !_keywordsWereSaved, (standard, level) => KeepsMark(standard, level, titleOut, longest));
        }
        // The stream cannot be unpacked: what it says about how it is packed cannot be right, it unpacks to too
        // much, or it uses a filter NuxPdf does not have. It is treated like a packet that cannot be read. A
        // refusal of strict mode is not caught.
        catch (PdfFormatException e) when (!e.IsRefusal) { reason = e.Message; cause = e; }
        catch (PdfNotSupportedException e) { reason = e.Message; cause = e; }

        // A packet that cannot be read is written back as it is. It may hold what nothing else in the file says,
        // such as the PDF/A identification, and a new packet made from the document information would lose that.
        // The document information has the new values, so the two may then disagree.
        if (packet is null)
        {
            // Nor can the statement that the file is PDF/A or PDF/UA be taken out of it. That it is still there is told in place of that.
            string still = "";
            foreach (var (standard, name) in new[] { (XmpPacket.PdfANamespace, "PDF/A"), (XmpPacket.PdfUaNamespace, "PDF/UA") })
                if (had is not null && XmpPacket.Names(had, standard) && WhyNoMark(standard, "", titleOut, longest) is { } why)
                    still += $" It still says that the file is {name}, which may no longer be true: {why}. Do not hand the saved file on as {name} before it was checked.";
            _marksOut.Clear();
            _log.Add(PdfWarningKind.MetadataNotUpdated,
                "The XMP metadata of the file could not be read, so saving did not bring it up to date with the document information. " + reason
                + " It was written back exactly as it was: the title, author and dates in it may now differ from those in the document information."
                + (changed.Count == 0 ? "" : " What was changed or cleared there may still be in it as it was: " + string.Join(", ", changed) + ".")
                + still
                + (_moreMetadata.Count == 0 ? "" : " These properties were not added: " + string.Join(", ", _moreMetadata.SelectMany(one => one.Values.Select(value => one.Prefix + ":" + value.Key))) + "."),
                stream.OriginNumber > 0 ? stream.OriginNumber : null, cause: cause, repair: false);
            return;
        }

        // A protected file that leaves its metadata readable has a stream readable only if the stream says it is
        // metadata. One that does not say so was encrypted in the file, an attachment that the catalog names for
        // one: what is written in its place does not say so either, and so is encrypted with the rest.
        OwnCatalog["Metadata"] = MetadataStream(stream.Dictionary, packet, !Security.KeepsMetadataReadable || stream.Dictionary.GetName("Type") == "Metadata");
        _metadataWritten = OwnCatalog["Metadata"];

        // The packet now says what the document information says, so the next save of this document compares
        // with that: a value that is set back to what the file had is then a change like any other.
        foreach (var (key, value) in current) _informationAsOpened[key] = value;
        _keywordsWereSaved |= changed.Contains("Keywords");
    }

    /// <summary>
    /// Warns when the XFA form of the file still has a value of the document information that was changed or cleared.
    /// </summary>
    /// <remarks>
    /// The program that makes an XFA form writes the title, the author and so on into it: in the description of the
    /// template (<c>desc</c>), in an XMP packet among its parts and in its settings (<c>config</c>). NuxPdf
    /// does not write XFA. Taking the form out, as setting a field does, would cost its calculations and checks, and
    /// for a form that is there only as XFA all of it, because of a value that no viewer shows from there. So the form
    /// stays and the program is told.
    /// </remarks>
    private void WarnOfXfa(Dictionary<string, string?> before)
    {
        var current = ReadInformation();
        var changed = new List<(string Key, Func<string, bool> Says)>();
        foreach (var (key, _, isDate) in InformationInXmp)
        {
            if (before[key] is not { } old || old == current[key] || string.IsNullOrWhiteSpace(old)) continue;
            XmpPacket.OldTexts texts = new();
            XmpPacket.OldDates dates = new();
            texts.Add(old);
            if (isDate && PdfDocumentInfo.ParseDate(old) is { } date) dates.Add(date);
            // Several authors are divided over elements, as keywords are.
            changed.Add((key, isDate ? dates.Say : key is "Author" or "Keywords" ? texts.HaveAllOf : texts.Say));
        }
        if (changed.Count == 0 || CatalogAsItIs.GetDict("AcroForm") is not { } acro || !FormAsRead.HasXfa(acro)) return;

        var found = new HashSet<string>();
        void Look(string text)
        {
            foreach (var (key, says) in changed) if (!found.Contains(key) && says(text)) found.Add(key);
        }
        bool read = false;
        try
        {
            // The parts of the form are one XML document together, cut at any place.
            using var whole = new MemoryStream();
            var parts = acro.Get("XFA") is PdfArray array ? array.Items.Select(item => item.Resolve()) : [acro.Get("XFA")!];
            foreach (var part in parts)
            {
                if (part is not PdfStream stream) continue;
                byte[] data = Filters.Decode(stream, DecodeLimit.Here(stream, XmpPacketLimit));
                // The limit is for all parts together. Data that is not packed is not held to it by Decode.
                if (whole.Length + data.Length > XmpPacketLimit) throw new XmlException("An XFA form that is too large.");
                whole.Write(data);
            }
            whole.Position = 0;
            using var xml = XmlReader.Create(whole, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            int inside = -1;      // how deep the element that describes the form is, while the reader is in it
            while (xml.Read())
            {
                // The reader keeps something for every open element. A form nested deeper than that was made to do harm.
                if (xml.NodeType == XmlNodeType.Element && xml.Depth >= XmpPacket.DeepestNesting) throw new XmlException("Elements that are nested too deep.");
                if (inside >= 0 && xml.Depth <= inside) inside = -1;
                if (xml.NodeType == XmlNodeType.Element && inside < 0 && xml.LocalName is "desc" or "RDF" or "config") inside = xml.Depth;
                if (inside < 0) continue;
                if (xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) Look(xml.Value);
                else if (xml.NodeType == XmlNodeType.Element)
                    while (xml.MoveToNextAttribute()) Look(xml.Value);
            }
            read = true;
        }
        // The XML reader throws this, and only this, for a form that is not well-formed, that has a document type
        // declaration, or whose bytes are not in its encoding. The two limits above throw it too. Whatever it could not read may have an old value.
        catch (XmlException) { }
        // Also what strict mode refuses: the form is not needed for the save, which copies it as it is.
        catch (PdfFormatException) { }
        catch (PdfNotSupportedException) { }

        var names = changed.Where(c => !read || found.Contains(c.Key)).Select(c => c.Key).ToList();
        if (names.Count == 0) return;
        _log.Note(PdfWarningKind.MetadataNotUpdated,
            "The document information was changed, and the file has its form as an XFA form (/XFA) too, which NuxPdf does not change. "
            + (read ? "The XFA form describes itself with values that are still the old ones: " : "The XFA form could not be read, and may still have the old values: ")
            + string.Join(", ", names) + ". A program that reads the XFA form finds them.");
    }
}
