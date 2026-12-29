using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // What was made for drawing, found by its object: the fonts with their faces, and the pictures. Those of imported
    // pages are here too: each document that came has its own in memory, and only the file that is saved has one for all.
    private readonly Dictionary<PdfRef, (PdfFontFace Face, FontBinding Binding)> _bindingOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfRef, PdfImage> _imageOf = new(ReferenceEqualityComparer.Instance);

    // For each face the fonts that the last save wrote for several documents, in their order, and what these had then.
    private readonly Dictionary<(PdfFontFace Face, bool ForTyping, int Index), (HashSet<object> Glyphs, PdfObject Font)?> _fontsShared = new();

    // Fonts of opened files that came with pages, each with what brought it: they can have letters of pages that did not come.
    private readonly List<(PdfDictionary Font, Importer By)> _fontsCame = new();

    /// <summary>What is written for the fonts of opened files that have letters which no page shows any more: see <see cref="LettersInUse"/>.</summary>
    private Dictionary<PdfRef, PdfRef>? FontsWithFewerLetters()
    {
        var fonts = _fontsCame.Where(came => came.By.BroughtAPart).Select(came => came.Font).ToList();
        if (_removedPages.Count > 0) fonts.AddRange(LettersInUse.FontsOf(_removedPages));
        return fonts.Count > 0 ? LettersInUse.Of(Trailer, fonts) : null;
    }

    /// <summary>Whether nothing was changed in the object of a picture: a program can reach it through the resources of a page.</summary>
    private static bool IsAsMade(PdfRef there, PdfImage image)
    {
        int left = 1000;
        return Importer.Alike(there, image.CreateXObject(), ref left);
    }

    /// <summary>A number that is the same for objects that say the same, or null for more than is looked at.</summary>
    internal static ulong? PrintOf(PdfObject of) => Importer.PrintOf(of, out _);

    /// <summary>
    /// Many documents that were just made and are merged have the same fonts and the same logo (NUXPDF-176: 100 letters
    /// with a logo were 7 MB in place of 0.1). While the file is written, the first of them that is met is written for
    /// all. A font is written last, with the glyphs of those that were met: what only a removed page had is not among
    /// them. A glyph has the same code in every document, as the face gives it.
    /// </summary>
    internal sealed class SharedInFile
    {
        private readonly PdfDocument _doc;
        private readonly Dictionary<PdfRef, PdfRef>? _fewerLetters;
        private readonly Dictionary<PdfImage, PdfRef> _smaller;
        private readonly Dictionary<PdfImage, PdfRef> _images = new(), _vectors = new();
        private readonly Dictionary<(PdfFontFace Face, bool ForTyping), List<Group>> _fonts = new();
        private readonly HashSet<PdfRef> _last = new(ReferenceEqualityComparer.Instance);
        // How many fonts of each face there are. One that is alone is written where it is met.
        private readonly Dictionary<(PdfFontFace Face, bool ForTyping), int> _count = new();

        private sealed class Group
        {
            public required PdfFontFace Face;
            public required int Index;
            public required PdfRef First, Ref;
            public required FontBinding All;
            public readonly HashSet<object> Glyphs = new(ReferenceEqualityComparer.Instance);

            public PdfObject Value(PdfDocument doc)
            {
                // One document that came several times, or whose pages came one by one.
                if (Glyphs.Count == 1) return First.Value;
                // As at the last save, where nothing changed since. A reproducible file is written twice in a save.
                if (doc._fontsShared.GetValueOrDefault((Face, All.ForTyping, Index)) is { } last && last.Glyphs.SetEquals(Glyphs)) return last.Font;
                All.Finish();
                doc._fontsShared[(Face, All.ForTyping, Index)] = (Glyphs, All.Ref.Value);
                return All.Ref.Value;
            }
        }

        /// <param name="doc">The document that is written.</param>
        /// <param name="fewerLetters">What <see cref="LettersInUse.Of"/> gave.</param>
        /// <param name="smaller">What <see cref="MakeImagesSmaller"/> gave.</param>
        public SharedInFile(PdfDocument doc, Dictionary<PdfRef, PdfRef>? fewerLetters, Dictionary<PdfImage, PdfRef> smaller)
        {
            _smaller = smaller;
            _doc = doc;
            _fewerLetters = fewerLetters;
            foreach (var (face, binding) in doc._bindingOf.Values)
                _count[(face, binding.ForTyping)] = _count.GetValueOrDefault((face, binding.ForTyping)) + 1;
        }

        /// <summary>The object that is written for this one: itself, or the one that several share.</summary>
        public PdfRef For(PdfRef asked)
        {
            if (_fewerLetters?.TryGetValue(asked, out var fewer) == true) return fewer;
            if (_doc._imageOf.TryGetValue(asked, out var image))
            {
                if (!IsAsMade(asked, image)) return asked;
                if (_smaller.TryGetValue(image, out var smaller)) return smaller;
                if (!_images.TryGetValue(image, out var first)) _images[image] = first = asked;
                return first;
            }
            if (_doc._vectorOf.TryGetValue(asked, out var vector))
            {
                // Drawn alike in every document. One with text has the fonts of its document, which have other letters: it stays.
                int left = 5000;
                return _vectors.TryAdd(vector, asked) || !Importer.Alike(_vectors[vector], asked, ref left) ? asked : _vectors[vector];
            }
            if (!_doc._bindingOf.TryGetValue(asked, out var font)) return asked;
            var key = (font.Face, font.Binding.ForTyping);
            if (_count[key] == 1 || !font.Binding.IsAsMade || font.Binding.ForMerged() is not { } made) return asked;
            // How many are asked: where every document says something else with a glyph, looking through all would cost the square.
            const int mostAsked = 8;
            if (!_fonts.TryGetValue(key, out var groups)) _fonts[key] = groups = new();
            var group = groups.Skip(groups.Count - mostAsked).FirstOrDefault(one => one.All.Fits(font.Binding));
            if (group is null)
            {
                Group added = null!;
                // Asked for when it is written, after everything else.
                var place = new PdfRef(() => added.Value(_doc));
                groups.Add(group = added = new Group { Face = font.Face, Index = groups.Count, First = asked, Ref = place, All = made });
                _last.Add(place);
            }
            if (group.Glyphs.Add(font.Binding.Glyphs)) group.All.Take(font.Binding);
            return group.Ref;
        }

        /// <summary>Whether an object is to be written after all others.</summary>
        public bool IsLast(PdfRef place) => _last.Contains(place);
    }

    private sealed partial class Importer
    {
        // The fonts of the source that have come, with what each had then.
        private readonly Dictionary<PdfRef, (FontBinding Ours, long Version)> _fontsBrought = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Before pages are imported: the fonts of the source say what was drawn so far. One that came before and has grown
        /// since is brought anew into the same place: every page that uses it, imported earlier or now, finds all its glyphs.
        /// </summary>
        private void BringFontsUpToDate()
        {
            foreach (var (_, binding) in _source._bindingOf.Values) binding.FinishWhenAsked();
            foreach (var (from, (ours, version)) in _fontsBrought.ToList())
            {
                var theirs = _source._bindingOf[from].Binding;
                if (theirs.Version == version) continue;
                ours.BecomeCopyOf(theirs);
                _fontsBrought[from] = (ours, theirs.Version);
            }
        }

        /// <summary>The copy of a font that the source draws with, which still knows its glyphs; null for any other object.</summary>
        private PdfRef? CopyOfFont(PdfRef from)
        {
            if (!_source._bindingOf.TryGetValue(from, out var drawn) || drawn.Binding.ForMerged() is not { } ours) return null;
            // One that came into the source with pages is an object like others, once the program changed it.
            if (!ReferenceEquals(_source._fonts.GetValueOrDefault(drawn.Face), drawn.Binding) && !drawn.Binding.IsAsMade) return null;
            ours.BecomeCopyOf(drawn.Binding);
            _fontsBrought[from] = (ours, drawn.Binding.Version);
            _target._bindingOf[ours.Ref] = (drawn.Face, ours);
            return ours.Ref;
        }

        /// <summary>Whether the source has, or had, pages that this did not bring, or fonts that may have more letters than its pages show.</summary>
        public bool BroughtAPart => _stays is not null || _copiesMade.Count < _source._pages.Count || _source._removedPages.Count > 0 || _source._fontsCame.Count > 0;

        /// <summary>Remembers a font of the source that is an object like others, and not one that it draws with.</summary>
        private void NoteFont(PdfObject copy)
        {
            if (copy is PdfDictionary font && font["Subtype"] is PdfName { Value: "Type0" }) _target._fontsCame.Add((font, _first ?? this));
        }

        /// <summary>Remembers which picture a copy is.</summary>
        private void IsPicture(PdfRef from, PdfRef copy)
        {
            if (_source._imageOf.TryGetValue(from, out var image)) _target._imageOf[copy] = image;
            if (_source._vectorOf.TryGetValue(from, out var vector)) _target._vectorOf[copy] = vector;
        }
    }
}
