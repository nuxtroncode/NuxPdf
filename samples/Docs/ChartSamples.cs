using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class ChartSamples
{
    public static void MonthlySalesAsBars()
    {
        #region Sample: MonthlySalesAsBars
        decimal[] amounts = [41200, 38900, 45100, 47800, 52300, 49600, 44100, 39800, 51200, 56700, 61900, 74300];
        var sales = amounts.Select((amount, i) => new Sale(new DateOnly(2027, i + 1, 1), amount)).ToList();

        // The language of the document is that of the numbers and dates in a chart.
        var doc = new Document { Title = "Sales in 2027", Language = "en-US" };
        var section = doc.AddSection();
        section.AddHeading("Sales in 2027");
        // Say in the title what the values are. The rest comes by itself.
        section.AddBarChart("Sales by month, in dollars", sales, sale => sale.Month, sale => sale.Amount);

        doc.Save("sales-chart.pdf");
        // Empty when every name had room.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: MonthlySalesAsBars
    public record Sale(DateOnly Month, decimal Amount);
    #endregion

    public static void LinesAndGroupedBars()
    {
        #region Sample: LinesAndGroupedBars
        // A null is a day without a value: a gap in the line.
        var days = Enumerable.Range(0, 60).Select(i => new Day(new DateOnly(2027, 3, 1).AddDays(i), 300 + 4 * i + i % 7 * 20,
            i is > 20 and < 25 ? null : 150 + 6 * i)).ToList();
        var quarters = new[] { new Quarter("Q1", 120, 80), new Quarter("Q2", 135, 92), new Quarter("Q3", 128, 110), new Quarter("Q4", 160, 121) };

        var doc = new Document { Title = "Visitors and orders", Language = "en-US" };
        var section = doc.AddSection();
        // Several values of each object: leave the value out, and add each with its name for the legend.
        section.AddLineChart("Visitors a day", days, day => day.Date)
            .AddSeries("Shop", day => day.Shop)
            .AddSeries("Website", day => day.Website);

        section.AddBarChart("Orders by region", quarters, quarter => quarter.Name)
            .AddSeries("North", quarter => quarter.North)
            .AddSeries("South", quarter => quarter.South);

        // The same on each other: each bar is the sum.
        var together = section.AddBarChart("Orders of both regions", quarters, quarter => quarter.Name, height: 150);
        together.AddSeries("North", quarter => quarter.North).AddSeries("South", quarter => quarter.South);
        together.Stacked = true;

        doc.Save("visitors-and-orders.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: LinesAndGroupedBars
    public record Day(DateOnly Date, int Shop, int? Website);
    public record Quarter(string Name, int North, int South);
    #endregion

    public static void PlanTargetAreasAndRing()
    {
        #region Sample: PlanTargetAreasAndRing
        var months = Enumerable.Range(1, 12).Select(i => new Month(new DateOnly(2027, i, 1), 40000 + i * 2500 + i % 3 * 4000, 45000 + i * 2000,
            300 + 20 * i, 120 + 35 * i)).ToList();

        var doc = new Document { Title = "The year in charts", Language = "en-US" };
        var section = doc.AddSection();
        // A line over bars: the plan, or the year before. A target is one straight line.
        section.AddBarChart("Sales and plan, in dollars", months, month => month.First)
            .AddSeries("Sales", month => month.Sales)
            .AddLine("Plan", month => month.Plan)
            .AddTarget("Break-even", 50000);

        // Areas that are added up: the upper edge is the sum of both.
        var visitors = section.AddLineChart("Visitors", months, month => month.First)
            .AddSeries("Shop", month => month.Shop)
            .AddSeries("Website", month => month.Website);
        visitors.Filled = true;
        visitors.Stacked = true;

        // A ring has the total in its middle.
        (string Name, int Count)[] answers = [("Yes", 61), ("No", 27), ("No opinion", 12)];
        var ring = section.AddPieChart("Answers", answers, answer => answer.Name, answer => answer.Count);
        ring.Ring = true;

        doc.Save("year-in-charts.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: PlanTargetAreasAndRing
    public record Month(DateOnly First, decimal Sales, decimal Plan, int Shop, int Website);
    #endregion

    public static void AChartInEachRow()
    {
        #region Sample: AChartInEachRow
        var products = new List<Product>
        {
            new("Desk lamp", 18.50m, [42, 45, 40, 51, 58, 62]),
            new("Office chair", 149m, [90, 96, 88, 101, 120, 134]),
            new("Notebook, A5", 3.20m, [12, 9, 15, 11, 8, 10]),
            new("Bookshelf", 212m, [31, 35, 33, 40, 44, 41]),
            new("Floor lamp", 64m, [70, 66, 58, 52, 47, 45]),
            new("Filing cabinet", 180m, [22, 25, 27, 24, 30, 36]),
            new("Standing desk", 420m, [55, 61, 72, 80, 95, 110]),
        };
        // The same range for each chart, or a small bar in one row would be as high as a large one in the next.
        int highest = products.Max(product => product.Sold.Max());

        var doc = new Document { Title = "Products", Language = "en-US" };
        var section = doc.AddSection();
        section.AddHeading("Our products");
        var table = section.AddTable<Product>(CultureInfo.GetCultureInfo("en-US"));
        table.AddColumn("Product", product => product.Name);
        table.AddColumn("Price", product => product.Price, "C2", width: 70);
        table.AddColumn("Sold, January to June", (cell, product) =>
        {
            // So low a chart is its bars alone.
            var chart = cell.AddBarChart(null, product.Sold.Index(), month => month.Index + 1, month => month.Item, height: 30);
            chart.ValueRange = (0, highest);
            chart.AltText = $"{product.Name}: {product.Sold[0]} sold in January and {product.Sold[^1]} in June";
        }, width: 160);
        table.AddRows(products);

        doc.Save("products-with-charts.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: AChartInEachRow
    public record Product(string Name, decimal Price, int[] Sold);
    #endregion

    public static void ChartsInBlackAndWhite()
    {
        #region Sample: ChartsInBlackAndWhite
        var teams = new List<Team>
        {
            new("Football", [18, 11, 16, 9]), new("Swimming", [12, 18, 6, 11]), new("Chess", [2, 12, 10, 5]), new("Tennis", [10, 6, 5, 6]), new("Gymnastics", [5, 3, 6, 4]),
        };
        var doc = new Document { Title = "New members", Language = "en-US" };
        var section = doc.AddSection();

        // The parts of a whole: a ring. The slices go round clockwise in the order of the legend, and the grays are far apart.
        var ring = section.AddPieChart("New members by team", teams, team => team.Name, team => team.Joined.Sum(), height: 150);
        ring.Ring = true;
        ring.Colors = [PdfColor.FromGray(0), PdfColor.FromGray(0.32), PdfColor.FromGray(0.54), PdfColor.FromGray(0.73), PdfColor.FromGray(0.89)];

        // Values over time: a small chart for each team, all of one height and on one scale. No color has to be told apart.
        section.AddHeading("New members in each quarter", level: 2);
        int highest = teams.Max(team => team.Joined.Max());
        var table = section.AddTable();
        table.Border = null;
        table.AddColumn();
        table.AddColumn();
        foreach (var two in teams.Chunk(2))
        {
            var row = table.AddRow();
            foreach (var team in two)
            {
                var chart = row.AddCell().AddBarChart(team.Name, team.Joined.Index(), quarter => $"Q{quarter.Index + 1}", quarter => quarter.Item, height: 100);
                chart.ValueRange = (0, highest);
                chart.Colors = [PdfColor.FromGray(0.3)];
            }
        }

        doc.Save("new-members.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: ChartsInBlackAndWhite
    public record Team(string Name, int[] Joined);
    #endregion

    public static void APieInADocumentAndOnAPage()
    {
        #region Sample: APieInADocumentAndOnAPage
        (string Name, decimal Amount)[] costs =
            [("Salaries", 412000), ("Materials", 158000), ("Rent", 96000), ("Marketing", 61000), ("Travel", 23500), ("Software", 18400), ("Insurance", 11200), ("Training", 5200)];

        var doc = new Document { Title = "Costs of the year", Language = "en-US" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var pie = doc.AddSection().AddPieChart("Costs of the year", costs, cost => cost.Name, cost => cost.Amount);
        pie.Format = "C0";
        doc.Save("costs.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);

        // At a fixed place: the left and the top edge, the width and the height, in points.
        var pdf = new PdfDocument();
        var page = pdf.AddPage(new PageSize(612, 396));
        page.Graphics.DrawChart(Chart.Pie("Costs of the year", costs, cost => cost.Name, cost => cost.Amount), 72, 72, 300, 180);
        pdf.Save("costs-at-a-fixed-place.pdf");
        foreach (var warning in pdf.Warnings) Console.WriteLine(warning);
        #endregion
    }

    public static void StepsAndTotals()
    {
        #region Sample: StepsAndTotals
        (string Name, decimal Amount)[] moves = [("Opening balance", 48200), ("Sales", 31500), ("Subscriptions", 8400), ("Wages", -22900), ("Rent", -6200)];
        // A total whose amount is null is worked out.
        Line[] lines = [new("Revenue", 912, true), new("Materials", -341), new("Wages", -228), new("Gross profit", null, true), new("Rent", -74), new("Interest", 12), new("Profit", null, true)];

        var doc = new Document { Title = "Cash and profit", Language = "en-US" };
        var section = doc.AddSection();
        // The first object is the start, the others are steps, and the end is added.
        section.AddWaterfallChart("Cash in March, in dollars", moves, move => move.Name, move => move.Amount);
        // With totals between, say which objects they are.
        section.AddWaterfallChart("From revenue to profit, in thousands", lines, line => line.Name, line => line.Amount, total: line => line.IsTotal);

        doc.Save("cash-and-profit.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: StepsAndTotals
    public record Line(string Name, decimal? Amount, bool IsTotal = false);
    #endregion

    public static void GoalsWithProgress()
    {
        #region Sample: GoalsWithProgress
        Goal[] goals = [new("New customers", 172, 200), new("Orders", 1310, 1000), new("Stores opened", 0, 4), new("Training days", 45, null),
            new("Repairs finished", 88, 120), new("Open days", 3, 6), new("Boats hired out", 640, 800), new("Trees planted", 27, 30)];

        var doc = new Document { Title = "Goals", Language = "en-US" };
        var section = doc.AddSection();
        section.AddHeading("Goals for 2027");
        var table = section.AddTable<Goal>(CultureInfo.GetCultureInfo("en-US"));
        table.AddColumn("Goal", goal => goal.Name);
        table.AddColumn("Now", goal => goal.Now, "N0", width: 60);
        table.AddColumn("Target", goal => goal.Target, "N0", width: 60);
        // The value and its goal, and not the percent.
        table.AddColumn("Reached", (cell, goal) => cell.AddProgressBar(goal.Now, goal.Target).SpaceAfter = 0, width: 150);
        table.AddRows(goals);

        doc.Save("goals.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: GoalsWithProgress
    public record Goal(string Name, int Now, int? Target);
    #endregion

    public static void APlanAndItsMilestones()
    {
        #region Sample: APlanAndItsMilestones
        DateOnly D(int month, int day) => new(2027, month, day);
        Job[] plan =
        [
            new("Interviews with customers", D(1, 11), D(2, 5)), new("Design", D(1, 25), D(3, 12)), new("Design approved", D(3, 15), D(3, 15), IsMilestone: true),
            new("Payment and orders", D(3, 8), D(5, 14)), new("Test with 20 customers", D(5, 17), D(6, 18)), new("Opening", D(6, 28), D(6, 28), IsMilestone: true),
            // A null is an end that is not known.
            new("Support", D(6, 28), null),
        ];

        var doc = new Document { Title = "Plan for the new shop", Language = "en-US" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        var chart = section.AddGanttChart("Plan for the new shop", plan, job => job.Name, job => job.Start, job => job.End, milestone: job => job.IsMilestone);
        // DateTime.Today for the day on which the program runs. Left out, there is no such line.
        chart.Today = new DateTime(2027, 4, 14);

        doc.Save("plan-for-the-shop.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: APlanAndItsMilestones
    public record Job(string Name, DateOnly? Start, DateOnly? End, bool IsMilestone = false);
    #endregion

    public static void APatternInManyValues()
    {
        #region Sample: APatternInManyValues
        string[] days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
        // One object for each cell, in any order.
        var visits = (from day in Enumerable.Range(0, 5) from hour in Enumerable.Range(8, 11)
                      select new Visit(days[day], hour, 70 - 6 * Math.Abs(hour - 12 - day % 2) + 7 * day)).ToList();

        var doc = new Document { Title = "Visitors", Language = "en-US" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        // The column, the row and the value of each object.
        section.AddHeatMap("Visitors by hour", visits, visit => visit.Hour, visit => visit.Day, visit => visit.Count);

        doc.Save("visitors-by-hour.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: APatternInManyValues
    public record Visit(string Day, int Hour, int Count);
    #endregion
}
