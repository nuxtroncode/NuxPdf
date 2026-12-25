var articles = StockReport.Read("input/stock.csv");
StockReport.Write(articles, "output/stock.pdf");
Console.WriteLine($"output/stock.pdf lists {articles.Count} articles.");
