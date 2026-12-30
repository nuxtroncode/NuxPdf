using System.Globalization;

namespace NuxPdf;

/// <summary>
/// The words that NuxPdf writes into a document by itself, in one language (NUXPDF-276). Nothing here needs a form for one and a form for many: where a number
/// can be any, the word stands before it, "Rows: 1", and "{0} values" is only written of more than 40.
/// </summary>
internal sealed record OwnWords
{
    /// <summary>The language, without a country.</summary>
    public required string Language { get; init; }
    /// <summary>Whether somebody who speaks the language has read the list. Until then a document in it has the English words, marked as English.</summary>
    public bool Checked { get; init; }

    // What stands on the page.
    public required string NoData { get; init; }
    public required string Other { get; init; }
    public required string Total { get; init; }
    /// <summary>{0}: the name on the certificate.</summary>
    public required string SignedBy { get; init; }

    // What is read aloud: the kinds of chart and of code.
    public required string Bar { get; init; }
    public required string Line { get; init; }
    public required string Area { get; init; }
    public required string Pie { get; init; }
    public required string Ring { get; init; }
    public required string Gantt { get; init; }
    public required string HeatMap { get; init; }
    public required string Waterfall { get; init; }
    public required string QrCode { get; init; }
    public required string Barcode { get; init; }

    // Before a name or a value.
    public required string OverLine { get; init; }
    public required string Target { get; init; }
    public required string Today { get; init; }
    /// <summary>{0}: how many, always more than 40. {1}, {2}: the first and the last with its name and value.</summary>
    public required string ValuesFromTo { get; init; }
    /// <summary>{0}, {1}: the lowest and the highest with its name and value.</summary>
    public required string LowestHighest { get; init; }
    public required string LowestHighestStep { get; init; }
    /// <summary>{0}: how many, always more than 40.</summary>
    public required string Tasks { get; init; }
    /// <summary>{0} to {1} of {2}.</summary>
    public required string TasksOf { get; init; }
    public required string RowsOf { get; init; }
    /// <summary>{0}, {1}: the first and the last with its dates.</summary>
    public required string FirstLast { get; init; }
    /// <summary>{0}: how many values, always more than 40. {1}, {2}: how many rows and columns, which can be 1.</summary>
    public required string Grid { get; init; }

    public static string With(string words, params object[] parts) => string.Format(CultureInfo.InvariantCulture, words, parts);

    public static readonly OwnWords English = new()
    {
        Language = "en", Checked = true,
        NoData = "No data", Other = "Other", Total = "Total", SignedBy = "Signed by {0}",
        Bar = "Bar chart", Line = "Line chart", Area = "Area chart", Pie = "Pie chart", Ring = "Ring chart", Gantt = "Gantt chart", HeatMap = "Heat map", Waterfall = "Waterfall chart",
        QrCode = "QR code", Barcode = "Barcode", OverLine = "Line", Target = "Target", Today = "Today",
        ValuesFromTo = "{0} values from {1} to {2}", LowestHighest = "; lowest {0}; highest {1}", LowestHighestStep = "; lowest step {0}; highest step {1}",
        Tasks = "{0} tasks", TasksOf = "Tasks {0} to {1} of {2}", RowsOf = "Rows {0} to {1} of {2}", FirstLast = ". First {0}; last {1}",
        Grid = "{0} values in rows: {1}, columns: {2}", // only a model for the others: English has "1 row" and "2 rows"
    };

    /// <summary>The lists there are. All but the English one are drafts that nobody who speaks the language has read. <see cref="Checked"/> is set when somebody has, and switches the list on.</summary>
    public static readonly OwnWords[] All =
    [
        English,
        new()
        {
            Language = "de",
            NoData = "Keine Daten", Other = "Sonstige", Total = "Gesamt", SignedBy = "Unterzeichnet von {0}",
            Bar = "Balkendiagramm", Line = "Liniendiagramm", Area = "Flächendiagramm", Pie = "Kreisdiagramm", Ring = "Ringdiagramm", Gantt = "Gantt-Diagramm", HeatMap = "Heatmap", Waterfall = "Wasserfalldiagramm",
            QrCode = "QR-Code", Barcode = "Strichcode", OverLine = "Linie", Target = "Ziel", Today = "Heute",
            ValuesFromTo = "{0} Werte von {1} bis {2}", LowestHighest = "; niedrigster Wert {0}; höchster Wert {1}", LowestHighestStep = "; niedrigster Schritt {0}; höchster Schritt {1}",
            Tasks = "{0} Aufgaben", TasksOf = "Aufgaben {0} bis {1} von {2}", RowsOf = "Zeilen {0} bis {1} von {2}", FirstLast = ". Erste {0}; letzte {1}",
            Grid = "{0} Werte, Zeilen: {1}, Spalten: {2}",
        },
        new()
        {
            Language = "fr",
            NoData = "Aucune donnée", Other = "Autres", Total = "Total", SignedBy = "Signé par {0}",
            Bar = "Graphique à barres", Line = "Graphique en courbes", Area = "Graphique en aires", Pie = "Graphique en secteurs", Ring = "Graphique en anneau", Gantt = "Diagramme de Gantt", HeatMap = "Carte de chaleur", Waterfall = "Graphique en cascade",
            QrCode = "Code QR", Barcode = "Code-barres", OverLine = "Courbe", Target = "Objectif", Today = "Aujourd'hui",
            ValuesFromTo = "{0} valeurs, de {1} à {2}", LowestHighest = "; minimum {0}; maximum {1}", LowestHighestStep = "; étape la plus basse {0}; étape la plus haute {1}",
            Tasks = "{0} tâches", TasksOf = "Tâches {0} à {1} sur {2}", RowsOf = "Lignes {0} à {1} sur {2}", FirstLast = ". Première {0}; dernière {1}",
            Grid = "{0} valeurs, lignes: {1}, colonnes: {2}",
        },
        new()
        {
            Language = "es",
            NoData = "Sin datos", Other = "Otros", Total = "Total", SignedBy = "Firmado por {0}",
            Bar = "Gráfico de barras", Line = "Gráfico de líneas", Area = "Gráfico de áreas", Pie = "Gráfico circular", Ring = "Gráfico de anillo", Gantt = "Diagrama de Gantt", HeatMap = "Mapa de calor", Waterfall = "Gráfico de cascada",
            QrCode = "Código QR", Barcode = "Código de barras", OverLine = "Línea", Target = "Objetivo", Today = "Hoy",
            ValuesFromTo = "{0} valores, de {1} a {2}", LowestHighest = "; mínimo {0}; máximo {1}", LowestHighestStep = "; paso más bajo {0}; paso más alto {1}",
            Tasks = "{0} tareas", TasksOf = "Tareas {0} a {1} de {2}", RowsOf = "Filas {0} a {1} de {2}", FirstLast = ". Primera {0}; última {1}",
            Grid = "{0} valores, filas: {1}, columnas: {2}",
        },
        new()
        {
            Language = "it",
            NoData = "Nessun dato", Other = "Altri", Total = "Totale", SignedBy = "Firmato da {0}",
            Bar = "Grafico a barre", Line = "Grafico a linee", Area = "Grafico ad aree", Pie = "Grafico a torta", Ring = "Grafico ad anello", Gantt = "Diagramma di Gantt", HeatMap = "Mappa di calore", Waterfall = "Grafico a cascata",
            QrCode = "Codice QR", Barcode = "Codice a barre", OverLine = "Linea", Target = "Obiettivo", Today = "Oggi",
            ValuesFromTo = "{0} valori, da {1} a {2}", LowestHighest = "; minimo {0}; massimo {1}", LowestHighestStep = "; passo più basso {0}; passo più alto {1}",
            Tasks = "{0} attività", TasksOf = "Attività da {0} a {1} di {2}", RowsOf = "Righe da {0} a {1} di {2}", FirstLast = ". Prima {0}; ultima {1}",
            Grid = "{0} valori, righe: {1}, colonne: {2}",
        },
        new()
        {
            Language = "pt",
            NoData = "Sem dados", Other = "Outros", Total = "Total", SignedBy = "Assinado por {0}",
            Bar = "Gráfico de barras", Line = "Gráfico de linhas", Area = "Gráfico de áreas", Pie = "Gráfico de pizza", Ring = "Gráfico de anel", Gantt = "Gráfico de Gantt", HeatMap = "Mapa de calor", Waterfall = "Gráfico de cascata",
            QrCode = "Código QR", Barcode = "Código de barras", OverLine = "Linha", Target = "Meta", Today = "Hoje",
            ValuesFromTo = "{0} valores, de {1} a {2}", LowestHighest = "; mínimo {0}; máximo {1}", LowestHighestStep = "; etapa mais baixa {0}; etapa mais alta {1}",
            Tasks = "{0} tarefas", TasksOf = "Tarefas {0} a {1} de {2}", RowsOf = "Linhas {0} a {1} de {2}", FirstLast = ". Primeira {0}; última {1}",
            Grid = "{0} valores, linhas: {1}, colunas: {2}",
        },
        new()
        {
            Language = "nl",
            NoData = "Geen gegevens", Other = "Overige", Total = "Totaal", SignedBy = "Ondertekend door {0}",
            Bar = "Staafdiagram", Line = "Lijndiagram", Area = "Vlakdiagram", Pie = "Cirkeldiagram", Ring = "Ringdiagram", Gantt = "Gantt-diagram", HeatMap = "Heatmap", Waterfall = "Watervaldiagram",
            QrCode = "QR-code", Barcode = "Streepjescode", OverLine = "Lijn", Target = "Doel", Today = "Vandaag",
            ValuesFromTo = "{0} waarden van {1} tot {2}", LowestHighest = "; laagste {0}; hoogste {1}", LowestHighestStep = "; laagste stap {0}; hoogste stap {1}",
            Tasks = "{0} taken", TasksOf = "Taken {0} tot en met {1} van {2}", RowsOf = "Rijen {0} tot en met {1} van {2}", FirstLast = ". Eerste {0}; laatste {1}",
            Grid = "{0} waarden, rijen: {1}, kolommen: {2}",
        },
        new()
        {
            Language = "pl",
            NoData = "Brak danych", Other = "Inne", Total = "Razem", SignedBy = "Podpisano przez: {0}",
            Bar = "Wykres słupkowy", Line = "Wykres liniowy", Area = "Wykres warstwowy", Pie = "Wykres kołowy", Ring = "Wykres pierścieniowy", Gantt = "Wykres Gantta", HeatMap = "Mapa cieplna", Waterfall = "Wykres kaskadowy",
            QrCode = "Kod QR", Barcode = "Kod kreskowy", OverLine = "Linia", Target = "Cel", Today = "Dzisiaj",
            // 42 and 45 have other forms of the word.
            ValuesFromTo = "Liczba wartości: {0}, od {1} do {2}", LowestHighest = "; najniższa {0}; najwyższa {1}", LowestHighestStep = "; najniższy krok {0}; najwyższy krok {1}",
            Tasks = "Liczba zadań: {0}", TasksOf = "Zadania od {0} do {1} z {2}", RowsOf = "Wiersze od {0} do {1} z {2}", FirstLast = ". Pierwsze {0}; ostatnie {1}",
            Grid = "Liczba wartości: {0}, wierszy: {1}, kolumn: {2}",
        },
        new()
        {
            Language = "sv",
            NoData = "Inga data", Other = "Övriga", Total = "Totalt", SignedBy = "Undertecknat av {0}",
            Bar = "Stapeldiagram", Line = "Linjediagram", Area = "Ytdiagram", Pie = "Cirkeldiagram", Ring = "Ringdiagram", Gantt = "Gantt-schema", HeatMap = "Värmekarta", Waterfall = "Vattenfallsdiagram",
            QrCode = "QR-kod", Barcode = "Streckkod", OverLine = "Linje", Target = "Mål", Today = "I dag",
            ValuesFromTo = "{0} värden från {1} till {2}", LowestHighest = "; lägsta {0}; högsta {1}", LowestHighestStep = "; lägsta steg {0}; högsta steg {1}",
            Tasks = "{0} uppgifter", TasksOf = "Uppgifter {0} till {1} av {2}", RowsOf = "Rader {0} till {1} av {2}", FirstLast = ". Första {0}; sista {1}",
            Grid = "{0} värden, rader: {1}, kolumner: {2}",
        },
        new()
        {
            Language = "da",
            NoData = "Ingen data", Other = "Andre", Total = "I alt", SignedBy = "Underskrevet af {0}",
            Bar = "Søjlediagram", Line = "Kurvediagram", Area = "Områdediagram", Pie = "Cirkeldiagram", Ring = "Ringdiagram", Gantt = "Gantt-diagram", HeatMap = "Varmekort", Waterfall = "Vandfaldsdiagram",
            QrCode = "QR-kode", Barcode = "Stregkode", OverLine = "Linje", Target = "Mål", Today = "I dag",
            ValuesFromTo = "{0} værdier fra {1} til {2}", LowestHighest = "; laveste {0}; højeste {1}", LowestHighestStep = "; laveste trin {0}; højeste trin {1}",
            Tasks = "{0} opgaver", TasksOf = "Opgaver {0} til {1} af {2}", RowsOf = "Rækker {0} til {1} af {2}", FirstLast = ". Første {0}; sidste {1}",
            Grid = "{0} værdier, rækker: {1}, kolonner: {2}",
        },
        new()
        {
            Language = "nb",
            NoData = "Ingen data", Other = "Andre", Total = "Totalt", SignedBy = "Signert av {0}",
            Bar = "Stolpediagram", Line = "Linjediagram", Area = "Arealdiagram", Pie = "Sektordiagram", Ring = "Ringdiagram", Gantt = "Gantt-diagram", HeatMap = "Varmekart", Waterfall = "Fossefallsdiagram",
            QrCode = "QR-kode", Barcode = "Strekkode", OverLine = "Linje", Target = "Mål", Today = "I dag",
            ValuesFromTo = "{0} verdier fra {1} til {2}", LowestHighest = "; laveste {0}; høyeste {1}", LowestHighestStep = "; laveste trinn {0}; høyeste trinn {1}",
            Tasks = "{0} oppgaver", TasksOf = "Oppgaver {0} til {1} av {2}", RowsOf = "Rader {0} til {1} av {2}", FirstLast = ". Første {0}; siste {1}",
            Grid = "{0} verdier, rader: {1}, kolonner: {2}",
        },
    ];

    /// <summary>For tests alone: this thread takes the lists that nobody has checked too.</summary>
    [ThreadStatic] internal static bool TakesUnchecked;

    /// <summary>The words for a document in a language (BCP 47): those of its list, or the English ones where there is none that was checked.</summary>
    public static OwnWords For(string? language)
    {
        string its = Primary(language);
        if (its == "no") its = "nb";
        return Array.Find(All, words => words.Language == its && (words.Checked || TakesUnchecked)) ?? English;
    }

    /// <summary>The language that English words are marked with in a document of another one, or null where the words are in the language of the document.</summary>
    public static string? MarkIn(string? language) => For(language) == English && Primary(language) != "en" ? "en" : null;

    private static string Primary(string? language)
    {
        int end = (language = (language ?? "").Trim()).AsSpan().IndexOfAny("-_.@");
        return (end < 0 ? language : language[..end]).ToLowerInvariant();
    }
}
