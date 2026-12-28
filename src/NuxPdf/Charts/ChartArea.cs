using NuxPdf.Layout;

namespace NuxPdf.Charts;

internal enum ChartKind { Bar, Line, Pie }

/// <summary>One value of each object of a chart. NaN: the object has none.</summary>
internal sealed record ChartSeries(string? Name, double[] Values);

/// <summary>The room a chart has, and what the text around it looks like.</summary>
/// <remarks>The height is infinite while only that or the description is asked for. Numbers and dates are written in the language, that of the document.</remarks>
internal sealed record ChartArea(double Width, double Height, PdfFontFamily Font, double FontSize, PdfColor TextColor, string? Language);
