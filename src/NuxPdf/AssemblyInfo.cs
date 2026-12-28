using System.Runtime.CompilerServices;

// Declared in source, not in the project file, so IDE analysis sees it before the first build.
[assembly: InternalsVisibleTo("NuxPdf.Tests")]
// Signs through PreparedSignature, and is released with this very version (NUXPDF-192).
[assembly: InternalsVisibleTo("NuxPdf.Signing")]
