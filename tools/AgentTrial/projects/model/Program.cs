var orders = Orders.Load("input/orders.json");
Console.WriteLine($"{orders.Count} orders, the newest of {orders.Max(order => order.Date):yyyy-MM-dd}");
