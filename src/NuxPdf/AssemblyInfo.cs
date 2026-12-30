using System.Runtime.CompilerServices;

// Declared in source, not in the project file, so IDE analysis sees it before the first build.
[assembly: InternalsVisibleTo("NuxPdf.Tests")]
// Signs through PreparedSignature, and is released with this very version (NUXPDF-192).
[assembly: InternalsVisibleTo("NuxPdf.Signing")]
// Gives each caller an object of its own for patterns that are read once, and is released with this very version (NUXPDF-244).
[assembly: InternalsVisibleTo("NuxPdf.Hyphenation")]
