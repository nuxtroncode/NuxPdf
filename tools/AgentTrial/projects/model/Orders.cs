using System.Text.Json;

/// <summary>An order as our shop exports it. What an order does not have is null.</summary>
public class Order
{
    public required string Number { get; set; }
    public DateOnly Date { get; set; }
    public required Customer Customer { get; set; }
    public string? CustomerReference { get; set; }
    public List<OrderLine> Lines { get; set; } = [];

    /// <summary>A part of the sum of the lines: 0.05 is 5 %.</summary>
    public decimal? Discount { get; set; }

    public string? Note { get; set; }
}

public class Customer
{
    public required string Company { get; set; }
    public string? Contact { get; set; }
    public required string Street { get; set; }
    public required string PostalCode { get; set; }
    public required string City { get; set; }
}

public class OrderLine
{
    public required string Product { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>In euros, without tax.</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>0.19 is 19 %.</summary>
    public decimal TaxRate { get; set; }
}

public static class Orders
{
    public static List<Order> Load(string path) =>
        JsonSerializer.Deserialize<List<Order>>(File.ReadAllText(path), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{path} holds no orders");
}
