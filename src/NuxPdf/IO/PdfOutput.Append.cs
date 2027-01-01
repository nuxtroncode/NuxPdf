using System.Buffers.Binary;
using NuxPdf.Objects;

namespace NuxPdf.IO;

/// <summary>Room that is kept in the file and filled in later, when what goes there is known: spaces, as many bytes as asked for.</summary>
internal sealed class PdfRoom(int length) : PdfObject
{
    public int Length => length;
    /// <summary>Where the room is in the file, once it was written; -1 before.</summary>
    public long At { get; private set; } = -1;
    internal override void Write(PdfOutput o)
    {
        if (At >= 0) throw new InvalidOperationException("The room was written twice.");
        At = o.Position;
        var b = new byte[length];
        b.AsSpan().Fill((byte)' ');
        o.Bytes(b);
    }
}

// NUXPDF-192. Adds objects to a file and leaves every byte that it has as it is (ISO 32000-2, 7.5.6).
internal sealed partial class PdfOutput
{
    private bool _appending;
    private int _next;

    public long Position => _pos;
    /// <summary>A small document that was drawn for this save, whose objects are written as new ones.</summary>
    public PdfReader? Drawing;

    public int GenerationOf(PdfRef r) => _appending && r.Number > 0 && ReferenceEquals(r.File, _file) ? _file!.GenerationOf(r) : 0;

    /// <summary>For the tests: writes values with the numbers they have in the file, to compare two files object by object.</summary>
    public static PdfOutput ForComparing(Stream to, PdfReader file) => new(to, file) { _appending = true, _next = int.MaxValue / 2 };

    /// <summary>Why nothing can be added to a file, or null. The file was read strictly, so that its tables are whole is known.</summary>
    public static string? WhyNotAppend(PdfReader file)
    {
        if (file.Trailer["Size"] is not PdfNumber size) return "its last table does not say how many objects there are (/Size)";
        // Objects at and beyond /Size do not exist. A greater /Size would bring them into the document.
        if (size.AsLong <= file.HighestNumber) return FormattableString.Invariant($"its last table says that object numbers end before {size.AsLong}, and it has an object {file.HighestNumber}");
        if (size.AsLong > 8_388_607) return "it has more objects than the format allows";
        if (file.Decryptor is { CannotWriteBack: { } protection }) return $"it is protected in a way that NuxPdf reads and cannot write: {protection}";
        return null;
    }

    /// <summary>
    /// The catalog of a protected file and what leads to it, where they are in an object stream. They are written again as they are, by themselves:
    /// Adobe Reader reads the catalog before it asks for the password, and calls the file damaged where that is encrypted (NUXPDF-327).
    /// </summary>
    public static IEnumerable<PdfRef> PackedOnTheWayToTheCatalog(PdfReader file)
    {
        if (file.Decryptor is null || file.Trailer.Get("Root") is not PdfDictionary) yield break;
        for (var at = file.Trailer["Root"] as PdfRef; at is not null; at = at.Value as PdfRef)
            if (file.IsPacked(at.Number)) yield return at;
    }

    /// <summary>Writes the file as it is, and after it the changed objects, what they lead to that is new, a table and a trailer.</summary>
    /// <param name="to">Where to. It is at its beginning.</param>
    /// <param name="file">The file, read strictly.</param>
    /// <param name="changed">The objects of the file that were changed. No other object of the file is written, but for the catalog of a protected file: see <see cref="PackedOnTheWayToTheCatalog"/>.</param>
    /// <param name="drawing">See <see cref="Drawing"/>.</param>
    public static void Append(Stream to, PdfReader file, IReadOnlyCollection<PdfRef> changed, PdfReader? drawing = null)
    {
        if (WhyNotAppend(file) is { } why) throw new PdfNotSupportedException("Nothing can be added to this file: " + why + ".");
        var o = new PdfOutput(to, file) { _appending = true, _next = (int)((PdfNumber)file.Trailer["Size"]!).AsLong, Drawing = drawing };
        if (file.Decryptor is { } kept) o.Encryptor = new Encryptor(kept);
        var d = file.TheBytes.Span;
        o.Bytes(d);
        if (d[^1] is not ((byte)'\n' or (byte)'\r')) o.Ascii("\n");

        var rows = new SortedDictionary<int, (long At, int Generation)>();
        foreach (var r in changed.Union(PackedOnTheWayToTheCatalog(file)))
        {
            if (!ReferenceEquals(r.File, file) || r.Number <= 0) throw new InvalidOperationException("Not an object of the file.");
            int generation = file.GenerationOf(r);
            if (generation != 0 && o.Encryptor is not null) throw new PdfNotSupportedException(FormattableString.Invariant($"Object {r.Number} of this protected file has the generation {generation}, and NuxPdf encrypts only objects of generation 0."));
            var value = r.Value;
            rows.Add(r.Number, (o._pos, generation));
            o.WriteIndirect(r.Number, value, generation);
        }
        while (o._pending.TryDequeue(out var r))
        {
            var value = r.Value;
            rows.Add(o._numbers[r], (o._pos, 0));
            o.WriteIndirect(o._numbers[r], value);
        }

        var t = new PdfDictionary();
        foreach (string key in new[] { "Root", "Info", "Encrypt" }) if (file.Trailer[key] is { } value) t[key] = value;
        var now = new PdfString(Guid.NewGuid().ToByteArray(), hex: true);
        t["ID"] = new PdfArray(new PdfObject[] { file.Trailer.GetArray("ID") is { Count: > 0 } id && id[0] is PdfString first ? new PdfString(first.Bytes, hex: true) : now, now });
        t.Set("Prev", file.LastTableAt);
        long table = o._pos;
        if (!file.LastTableIsStream)
        {
            var sb = new System.Text.StringBuilder("xref\n");
            foreach (var (from, run) in Runs(rows))
            {
                sb.Append(from).Append(' ').Append(run.Count).Append('\n');
                foreach (var (at, generation) in run) sb.Append(at.ToString("D10")).Append(' ').Append(generation.ToString("D5")).Append(" n \n");
            }
            o.Ascii(sb.ToString());
            t.Set("Size", (long)o._next);
            o.Ascii("trailer\n");
            t.Write(o);
        }
        else
        {
            int number = o._next++;
            rows.Add(number, (table, 0));
            var index = new PdfArray();
            var data = new MemoryStream();
            var row = new byte[7];
            foreach (var (from, run) in Runs(rows))
            {
                index.Add(new PdfNumber((long)from));
                index.Add(new PdfNumber((long)run.Count));
                foreach (var (at, generation) in run)
                {
                    row[0] = 1;
                    BinaryPrimitives.WriteUInt32BigEndian(row.AsSpan(1), checked((uint)at));
                    BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(5), checked((ushort)generation));
                    data.Write(row);
                }
            }
            t.Set("Type", "XRef");
            t.Set("Size", (long)o._next);
            t["W"] = new PdfArray(new PdfObject[] { new PdfNumber(1L), new PdfNumber(4L), new PdfNumber(2L) });
            t["Index"] = index;
            o.Ascii(number + " 0 obj\n");
            PdfStream.Create(data.ToArray(), compress: true, t).Write(o); // never encrypted
            o.Ascii("\nendobj\n");
        }
        o.Ascii("\nstartxref\n" + table + "\n%%EOF\n");
    }

    private static IEnumerable<(int From, List<(long At, int Generation)> Run)> Runs(SortedDictionary<int, (long, int)> rows)
    {
        int from = 0;
        var run = new List<(long, int)>();
        foreach (var (number, row) in rows)
        {
            if (run.Count > 0 && number != from + run.Count) { yield return (from, run); run = new(); }
            if (run.Count == 0) from = number;
            run.Add(row);
        }
        if (run.Count > 0) yield return (from, run);
    }
}
