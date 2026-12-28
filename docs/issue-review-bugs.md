# Common PDF library bug classes

Reviewed on 2026-11-24: bug classes that come up repeatedly in the public issue trackers of .NET
PDF libraries, taken from issue titles and descriptions only. No source code, patches or attached
files were read. Every condition below was reproduced with input generated for this project.

Status: **held** = NuxPdf already behaved correctly and now has a test; **fixed** = it did not,
and was changed; **gap** = not addressed.

## Images

| Bug class | Status | Test |
|---|---|---|
| PNG comes out skewed or garbled at odd widths and low bit depths | held | 93 generated PNG variants compared pixel by pixel with a reference decoder; `PngVariantsDecodeToTheSamePixels` |
| PNG transparency lost, or transparent areas turn black | held for alpha channels and palettes; **fixed** for a single transparent colour, which was ignored | same |
| Interlaced PNG cannot be loaded | **fixed**: was rejected, now decoded | same |
| 16-bit PNG | held | same |
| Photos appear rotated or flipped | **fixed**: the camera's orientation flag was ignored | `PhotoOrientationIsApplied`; all 8 orientations compared against a reference |
| Truncated or unusual JPEG crashes the loader | held (clean `PdfNotSupportedException`) | image fuzzing |
| Every image drawn is the first image | held | `ImportedLinksFollowTheirPagesOrAreDropped` |
| Image from a stream, including one that cannot seek | held | `NonSeekableStreamsWork` |
| CMYK JPEG colours | held for a file with Adobe's marker, whose inverted values are turned back; **fixed** for a file without it, which was turned round too and came out as its negative (NUXPDF-29). Colours differ slightly between viewers, which is inherent to CMYK | `ACmykJpegComesOutInItsColoursWithAdobesSegmentAndWithoutIt`, drawn by an independent reader |

## Reading existing files

| Bug class | Status | Test |
|---|---|---|
| File cannot be opened: bad offsets, junk before the header, padding after the end | held | `ReaderCopesWithCommonFileDefects` |
| Wrong or missing stream length, missing `endobj` | held | same |
| References to objects that do not exist | held | same |
| Pages missing or miscounted: odd page trees, inherited sizes | held | same |
| Newer object versions from incremental saves ignored | held (was implemented but untested) | same |
| Stack overflow or endless loop on corrupt input | held (limits added in the previous round) | `HostileInputIsRejectedWithoutCrashing`, fuzzing |
| Integer overflow, out-of-memory on large or odd files | held, except files over 2 GB: **gap** | fuzzing |
| Opening from a stream that cannot seek | held | `NonSeekableStreamsWork` |
| Encrypted files: revision 5/6, crypt filters, empty strings | held | `EncryptedFilesOpenWithEitherPassword`, `EncryptionRoundTrips` |
| Protected output cannot be opened or shows scrambled properties | held with qpdf, Poppler and a third independent reader. Not checked in Edge or Acrobat | manual |

## Changing existing files

| Bug class | Status | Test |
|---|---|---|
| Text added to an existing page comes out upside down, mirrored or scaled | **fixed**: content that left graphics states open leaked its transformation into ours | `StampsStayUprightOnRotatedAndUnbalancedPages` |
| Stamps land sideways on scanned (rotated) pages | **fixed**: drawing, page size and links now refer to the page as displayed | same, plus rendering all four rotations |
| Copied pages carry broken links or annotations; copying fails when links are present | **fixed**: links to pages that were not copied were left pointing at nothing and are now removed; links to copied pages are kept | `ImportedLinksFollowTheirPagesOrAreDropped` |
| Filled form fields invisible in some viewers | partly held: we draw text-field appearances ourselves. Not checked in Acrobat | `FormsCanBeReadAndFilled` |
| Viewer asks to save on closing | unknown: cannot be checked without Acrobat | |

## Text and fonts

| Bug class | Status | Test |
|---|---|---|
| Bold and italic silently ignored when only a regular font file is available (typical in containers) | **fixed**: missing styles are now imitated | `MissingBoldAndItalicAreImitated` |
| "No fonts installed" on servers and containers | not applicable: fonts are loaded from files, never from the system | |
| Unusual characters crash: surrogate pairs, characters missing from the font | held | `AwkwardTextIsHandled` |
| Control characters print as boxes | **fixed**: tabs become spaces, other control characters are dropped | same |
| Symbol fonts such as Wingdings show nothing | **fixed** in code, untested: no symbol font was available to test with | |
| Composite glyphs incomplete after subsetting | held by design (components are followed recursively), not separately tested | |
| Output depends on the server's culture (decimal commas, Turkish i, neutral cultures) | held | `OutputDoesNotDependOnTheCurrentCulture` |
| Numbers written in exponent form make the file unreadable for Acrobat | held | `AwkwardTextIsHandled` |
| Chinese, Japanese, Korean text | partly held: glyphs render from an embedded font and lines break between characters; proper CJK line-breaking rules are a **gap** | |

## Layout

| Bug class | Status | Test |
|---|---|---|
| Exception or endless loop for particular content near a page boundary | held, after one **fix**: a header-row count larger than the table crashed | `RandomDocumentsAlwaysLayOut` and the extended layout fuzzer |
| Word followed by a long run of spaces; text narrower than one character | held | `AwkwardTextIsHandled` |
| Row-span background or borders wrong | held | visual check of the sample report |
| Tables with row spans taller than a page do not paginate | held, after a **fix**: the rows are divided where the page ends, and the cell with its box and content goes on with them | `PageBreakTests` (the tests on joined rows) |
| Headings do not appear in bookmarks unless followed by text | held | `TableOfContentsBookmarksAndReferences` |
| Corrupt accessibility structure | held | `TaggedOutputIsConsistent` |
| Shared state breaks under concurrent use | held, after **fixes**: one cache (in the previous round); the shared fonts could be changed by any caller; a font or image made from bytes kept the caller's array, and a pen the array of its dash pattern | `RenderingIsSafeAcrossThreads` and the other tests in `ConcurrencyTests`, `NoSharedFontObjectHasAnythingACallerCanSet`, `APenKeepsACopyOfItsDashPattern` |
| Documents stay in memory | held by design: no static caches hold documents. Not measured | |

## Not applicable or out of scope

- Dependency conflicts and vulnerable transitive packages (a large group of
  reports): NuxPdf has no dependencies.
- Charts, barcodes other than QR codes, digital signatures, PDF/A, text extraction, rendering to images: not features of
  this library. They belong to the feature-demand review, not this one.
