namespace NuxPdf.Charts;

// Tasks as bars over dates (NUXPDF-233).
internal sealed partial class ChartPainter
{
    private static readonly PdfColor Now = PdfColor.FromHex("#9A4A00"), Hair = PdfColor.FromHex("#E9E9E9");

    private ChartRows GanttRows()
    {
        var tasks = _chart.Tasks!;
        string[] names = [.. KeyNames(_labels, null, out _).Select(FullName)];
        var rows = new ChartRows
        {
            DateCulture = _dateCulture, Names = names, NameRoom = Math.Min(names.Max(Wide), W * 0.36) + 0.01,
            WholeDays = tasks.TrueForAll(t => (t.Start ?? default).TimeOfDay == default && (t.End ?? default).TimeOfDay == default),
        };
        rows.Heights = Array.ConvertAll(names, n => Math.Max(1, Wrap(n, _text, rows.NameRoom, 3, note: false).Count) * _line + 5);
        var today = _chart.Today;
        var (from, to) = (DateTime.MaxValue, DateTime.MinValue);
        bool openEnd = false, openStart = false;
        foreach (var t in tasks)
        {
            foreach (var date in new[] { t.Start, t.End }) if (date is { } d) { if (d < from) from = d; if (d > to) to = d; }
            openEnd |= t is { Start: not null, End: null, Milestone: false };
            openStart |= t is { Start: null, End: not null, Milestone: false };
        }
        // What has no end goes on until today at the least.
        if (openEnd && today > to) to = rows.WholeDays ? today.Value.Date : today.Value;
        to = Ended(to, rows.WholeDays);
        if (to <= from) (from, to) = from < DateTime.MaxValue.AddDays(-1) ? (from, from.AddDays(1)) : (from.AddDays(-1), from);
        // Room for the points of open ends.
        var more = (to - from) / 25;
        if (openEnd && to < DateTime.MaxValue - more) to += more;
        if (openStart && from > DateTime.MinValue + more) from -= more;
        (rows.From, rows.To) = (from, to);
        // The middle of the day where it is one without a time.
        if (today is { } now && now >= from && now < to) rows.Today = rows.WholeDays && now.TimeOfDay == default ? now.AddHours(12) : now;
        rows.Around = 2 * _line + 4 + (rows.Today != null ? _line + 2 : 0);
        return rows;
    }

    /// <summary>A day without a time is whole: a task that ends on it ends with it.</summary>
    private static DateTime Ended(DateTime day, bool wholeDays) => wholeDays && day < DateTime.MaxValue.Date ? day.AddDays(1) : day;

    private void Gantt(double top, double H, bool bare)
    {
        var g = _g!;
        var (from, to) = (Plan.From, Plan.To);
        if (!bare && H - top - Plan.Around < _line) { TooLow(H); bare = true; }
        double left = bare ? 0 : Plan.NameRoom + 10, days = (to - from).TotalDays, room = W - left;
        double X(DateTime d) => left + Math.Clamp((d - from).TotalDays / days, 0, 1) * room;
        double head = bare ? top : top + 2 * _line + 4, foot = bare || Plan.Today is null ? H : H - _line - 2;
        double part = (foot - head) / (PartHeight - Plan.Around);
        if (!bare) GanttAxis(X, top, head, foot);
        int hidden = 0;
        double y = head, end = double.NegativeInfinity;
        for (int i = First; i <= Last; i++)
        {
            var task = _chart.Tasks![i];
            double row = Plan.Heights[i] * part, middle = y + row / 2, thick = Math.Min(11, row * 0.62);
            if (!bare)
            {
                if (row > 6) g.DrawLine(new PdfPen(Hair, 0.5), 0, y + row, W, y + row);
                if (!RowName(Plan.Names[i], 0, Plan.NameRoom, middle, row, head, foot, ref end, 0)) hidden++;
            }
            var (start, last) = task.Start > task.End ? (task.End, task.Start) : (task.Start, task.End);
            if (task.Milestone && MarkOf(task) is { } at)
            {
                double r = Math.Min(5.5, row * 0.42), x = At(at, r);
                g.DrawPolygon(null, Solid, (x, middle - r), (x + r, middle), (x, middle + r), (x - r, middle));
                if (!bare && row >= _line && DatePlace(at, x, r) is { } beside)
                {
                    string text = Day(at);
                    // The lines of the dates end at the text.
                    g.DrawRectangle(null, PdfColor.White, beside - 1.5, middle - _line * 0.45, Math.Min(W, beside + Wide(text) + 1.5) - beside + 1.5, _line * 0.9);
                    Put(text, beside, middle, _area.TextColor);
                }
            }
            else if (start != null || last != null)
            {
                double a = start is { } s ? X(s) : left, b = last is { } e ? X(Ended(e, Plan.WholeDays)) : W;
                if (b - a < 1.5) { b = Math.Min(W, a + 1.5); a = Math.Max(0, b - 1.5); }
                double tip = Math.Min(5, (b - a) / 2);
                // An open end is a point, as of an arrow: it goes on.
                if (start is null) g.DrawPolygon(null, Color(0), (a, middle), (a + tip, middle - thick / 2), (b, middle - thick / 2), (b, middle + thick / 2), (a + tip, middle + thick / 2));
                else if (last is null) g.DrawPolygon(null, Color(0), (a, middle - thick / 2), (b - tip, middle - thick / 2), (b, middle), (b - tip, middle + thick / 2), (a, middle + thick / 2));
                else g.DrawRectangle(null, Color(0), a, middle - thick / 2, b - a, thick);
            }
            y += row;
        }
        if (Plan.Today is { } now)
        {
            double x = X(now);
            g.DrawLine(new PdfPen(PdfColor.White, 2.6), x, head, x, foot);
            g.DrawLine(new PdfPen(Now, 1.2) { DashPattern = [4, 2] }, x, head, x, foot);
            string text = Day(_chart.Today!.Value);
            if (!bare) Put(text, Math.Max(Wide(text) / 2, Math.Min(x, W - Wide(text) / 2)), foot + 2 + _line / 2, Now, 0.5);
        }
        if (hidden > 0) _said.Add($"{hidden} of its {_count} names are not shown. {MoreHeight}");
        // A chart has one warning, that of its first part: it says what is true of all.
        if (First == 0) OfAllTasks(bare, part);

        double At(DateTime day, double r) => Math.Max(left + r, Math.Min(X(Plan.WholeDays ? day.AddHours(12) : day), W - r));

        // The date of a milestone is at its right, or at its left, where neither the edge nor the line of today is in the way. Null where it has room at neither.
        double? DatePlace(DateTime day, double x, double r)
        {
            double wide = Wide(Day(day)), now = Plan.Today is { } today ? X(today) : double.NegativeInfinity;
            foreach (double a in new[] { x + r + 3, x - r - 3 - wide }) if (a >= left && a + wide <= W && !(now > a - 2 && now < a + wide + 2)) return a;
            return null;
        }

        void OfAllTasks(bool bare, double part)
        {
            var tasks = _chart.Tasks!;
            var turned = Enumerable.Range(0, _count).Where(i => tasks[i].Start > tasks[i].End && !tasks[i].Milestone).ToList();
            var marks = Enumerable.Range(0, _count).Where(i => tasks[i].Start > tasks[i].End && tasks[i].Milestone).ToList();
            if (turned.Count > 0)
                _said.Add($"\"{Shown(Plan.Names[turned[0]])}\" ends before it starts{(turned.Count > 1 ? $", as {turned.Count - 1} more of its tasks" : "")}. {(turned.Count > 1 ? "They are" : "It is")} drawn from the earlier date to the later one");
            if (marks.Count > 0)
                _said.Add($"\"{Shown(Plan.Names[marks[0]])}\" ends before it starts{(marks.Count > 1 ? $", as {marks.Count - 1} more of its milestones" : "")}. It is drawn on the later date, {Day(MarkOf(tasks[marks[0]])!.Value)}");
            if (bare) return;
            int without = Enumerable.Range(0, _count).Count(i => tasks[i] is { Milestone: true } t && MarkOf(t) is { } at && Plan.Heights[i] * part is var row && (row < _line || DatePlace(at, At(at, Math.Min(5.5, row * 0.42)), Math.Min(5.5, row * 0.42)) is null));
            if (without > 0) _said.Add($"{(without == 1 ? "the date of a milestone is" : $"the dates of {without} milestones are")} not shown. Make it wider or higher");
            if (_area.IsPart) NotWhole(3);
        }
    }

    /// <summary>The date of a milestone: its end, or its start where that is later or there is no end.</summary>
    private static DateTime? MarkOf(ChartTask t) => t.Start > t.End ? t.Start : t.End ?? t.Start;

    /// <summary>Notes the names of all rows that are cut in so many lines.</summary>
    private void NotWhole(int lines) { foreach (string name in Plan.Names) if (!Whole(name, Plan.NameRoom, lines)) _cut.Add(name); }

    private string Day(DateTime d) => _chart.LabelFormat is { } format ? Written(d, format)
        : ChartLabels.Of(InCalendar(d), 'd', false, _dateCulture).Text + (Plan.WholeDays || d.TimeOfDay == default ? "" : " " + Written(d, "t"));

    /// <summary>The dates above, in the smallest unit whose texts have room, with the larger unit above them.</summary>
    private void GanttAxis(Func<DateTime, double> X, double top, double head, double foot)
    {
        var g = _g!;
        var (from, to) = (Plan.From, Plan.To);
        double left = X(from);
        g.DrawLine(new PdfPen(Axis, 0.75), left, head, W, head);
        foreach (var step in ChartLabels.Steps.SelectMany(one => one is ('t', 60) ? new (char Unit, int Step)[] { one, ('t', 120) } : [one]))
        {
            bool time = step.Unit is 's' or 't', week = step is ('d', 7);
            // Of more than ten weeks the months say more than each second Sunday.
            if (time && Plan.WholeDays || step is ('d', 14) || week && (to - from).TotalDays > 70) continue;
            // A unit that begins before the chart has its text in the part of it that is seen.
            var begin = time ? from.AddTicks(-(from.TimeOfDay.Ticks % (step.Step * (step.Unit == 's' ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute)))) : from.Date;
            while (week && begin.DayOfWeek != _culture.DateTimeFormat.FirstDayOfWeek && begin > DateTime.MinValue.AddDays(1)) begin = begin.AddDays(-1);
            if ((step.Unit is 'M' or 'y' ? Months(from, to, step, 90) : ChartLabels.Dates(begin, to, step, 90)) is not { } all) continue;
            all.RemoveAll(d => d >= to);
            var ticks = new List<(double A, double B, string Text, string Above, bool Starts)>();
            // "1 Mar 2027" is not in a chart that begins on the 2nd: such a format has the first date of the chart in its place, at the left edge.
            bool atEdge = false;
            for (int i = 0; i < all.Count; i++)
            {
                var next = i + 1 < all.Count ? all[i + 1] : to;
                if (next <= from) continue;
                var (text, above) = _chart.LabelFormat is { } format ? (Written(!week && all[i] < from ? from : all[i], format), "")
                    : step.Unit == 'd' ? (Written(all[i], "%d"), Written(all[i], _dateCulture.DateTimeFormat.YearMonthPattern.Replace("MMMM", "MMM")))
                    : ChartLabels.Of(InCalendar(all[i]), step.Unit, from.Year != to.Year, _dateCulture);
                if (!week && all[i] < from && _chart.LabelFormat is { } own) atEdge = text != Written(all[i], own);
                ticks.Add((X(all[i]), X(next), text, above, all[i] >= from));
            }
            // Each text is in the middle of its day, month or year, and at the beginning of a time or of several of them. Only those cut off at the ends may be without one.
            int inner = ticks.Count > 2 ? 1 : 0;
            bool Fits((double A, double B, string Text, string Above, bool Starts) t) => Wide(t.Text) + (time ? 10 : 5) <= t.B - t.A;
            // Of a week that began before the chart, the first day is not in it.
            bool Has((double A, double B, string Text, string Above, bool Starts) t) => Fits(t) && (t.Starts || !week);
            if (!ticks.Exists(Has) || !ticks.Skip(inner).SkipLast(inner).All(Fits)) continue;
            double end = double.NegativeInfinity;
            string last = "";
            bool any = false;
            for (int i = 0; i < ticks.Count; i++)
            {
                var t = ticks[i];
                bool larger = t.Above != last;
                if (t.Starts && t.A > left + 0.5) g.DrawLine(new PdfPen(Grid, 0.5), t.A, larger && i > 0 ? top : top + _line, t.A, foot);
                bool one = step.Step == 1 && !time && (t.Starts || !atEdge);
                if (Has(t)) Put(t.Text, one ? (t.A + t.B) / 2 : t.A + 2.5, top + _line * 1.5, Muted, one ? 0.5 : 0);
                if (larger)
                {
                    double until = ticks.Skip(i).TakeWhile(o => o.Above == t.Above).Last().B;
                    if (t.Above != "" && t.A >= end && Wide(t.Above) + 5 <= until - t.A) { Put(t.Above, t.A + 2.5, top + _line / 2, Muted); any = true; }
                    end = until;
                }
                last = t.Above;
            }
            if (!any && ticks[0].Above != "" && Wide(ticks[0].Above) + 2.5 <= W - left) Put(ticks[0].Above, left + 2.5, top + _line / 2, Muted);
            return;
        }
        _said.Add("its dates have no room. Make it wider");
    }

    /// <summary>
    /// The first days of the months or years from that in which the chart begins, in the calendar of the culture: those of Iran and Saudi Arabia begin their months on other days,
    /// and the name of a month stands above its own days. Null where there are more than so many.
    /// </summary>
    private List<DateTime>? Months(DateTime from, DateTime to, (char Unit, int Step) by, int most)
    {
        if ((to - from).TotalDays / ((by.Unit == 'M' ? 30 : 365) * by.Step) > most) return null;
        var calendar = _dateCulture.DateTimeFormat.Calendar;
        from = InCalendar(from);
        int least = calendar.GetYear(calendar.MinSupportedDateTime), year = calendar.GetYear(from);
        var all = new List<DateTime>();
        try
        {
            if (by.Unit == 'M')
                for (var at = calendar.ToDateTime(year, (calendar.GetMonth(from) - 1) / by.Step * by.Step + 1, 1, 0, 0, 0, 0); at <= to; at = calendar.AddMonths(at, by.Step)) all.Add(at);
            else
                for (year = year / by.Step * by.Step; calendar.ToDateTime(Math.Max(least, year), 1, 1, 0, 0, 0, 0) is var at && at <= to; year += by.Step) all.Add(at);
        }
        catch (ArgumentOutOfRangeException) { }
        return all;
    }

    private string GanttWords()
    {
        var tasks = _chart.Tasks!;
        string form = Plan.WholeDays ? "d MMM yyyy" : Spoken(ChartLabels.Unit([.. tasks.SelectMany(t => new[] { t.Start, t.End }).Where(d => d != null).Select(d => d!.Value)]) is 's' ? 's' : 't');
        string On(DateTime? d) => d is { } day ? Written(day, form) : "";
        string Dates(ChartTask t) => t.Milestone || t.Start == t.End ? On(MarkOf(t)) is { Length: > 0 } one ? one : "\u2013" : $"{On(t.Start)} \u2013 {On(t.End)}".Trim();
        string One(int i) => $"{Plan.Names[i]}: {Dates(tasks[i])}";
        int count = Last - First + 1;
        string words = _area.IsPart ? OwnWords.With(_words.TasksOf, First + 1, Last + 1, _count) : count > MostSaid ? OwnWords.With(_words.Tasks, count) : "";
        if (count > MostSaid)
        {
            var dates = tasks.Skip(First).Take(count).SelectMany(t => new[] { t.Start, t.End }).Where(d => d != null).ToList();
            words += (dates.Count == 0 ? "" : $", {On(dates.Min())} \u2013 {On(dates.Max())}") + OwnWords.With(_words.FirstLast, One(First), One(Last));
        }
        else words += (words == "" ? "" : ". ") + string.Join("; ", Enumerable.Range(First, count).Select(One));
        return words + (Plan.Today != null ? $". {_words.Today}: {On(_chart.Today)}" : "");
    }
}
