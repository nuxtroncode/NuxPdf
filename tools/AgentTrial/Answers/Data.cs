using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>The data of the tasks "model", "change", "existing-update" and "vague".</summary>
static class Data
{
    static readonly JsonSerializerOptions Readable = new(JsonSerializerOptions.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string Member = """
        {
          "id": "HRC-2044",
          "person": { "first": "Zoë", "last": "Fairhaven", "birthday": "1990-02-03" },
          "address": { "line1": "12 Harbour Road", "zip": "20017", "city": "Springfield" },
          "mail": "zoe.fairhaven@example.com",
          "subscription": { "kind": "Family", "perMonth": 24.5 },
          "newsletter": true
        }

        """;

    /// <summary>Five orders: with everything, without what can be missing, over several pages, with a very long name, and without lines.</summary>
    public static string Orders()
    {
        object Line(string product, decimal quantity, decimal unitPrice, decimal taxRate) => new { product, quantity, unitPrice, taxRate };
        var many = Enumerable.Range(1, 64).Select(n => Line($"Regalbrett {n:00} in {(n % 3 == 0 ? "Eiche" : n % 3 == 1 ? "Buche" : "Kiefer")}, {40 + n} cm", n % 7 + 1, 11.20m + n * 0.35m, n % 5 == 0 ? 0.07m : 0.19m));
        const string longName = "Höhenverstellbarer Schreibtisch mit Kabeldurchführung, Schubladencontainer und Bildschirmhalterung, Tischplatte aus geölter Eiche, "
            + "160 x 80 cm, Gestell in Anthrazit, mit Memoryfunktion für vier Höhen und Kollisionsschutz, inklusive Montagematerial und Aufbauanleitung";
        var orders = new object[]
        {
            new
            {
                number = "2027-0041", date = "2027-02-03",
                customer = new { company = "Müller & Söhne GmbH", contact = "Zoë Fairhaven", street = "Hafenstraße 12", postalCode = "20457", city = "Hamburg" },
                customerReference = "EK-7731",
                lines = new[] { Line("Bürostuhl Modell Kiel", 6, 249.00m, 0.19m), Line("Fachbuch Ergonomie am Arbeitsplatz", 4, 38.50m, 0.07m), Line("Kabel, lose vom Meter", 2.5m, 3.60m, 0.19m) },
                discount = 0.05m,
                note = "Bitte liefern Sie an das Tor in der Hofeinfahrt. Der Pförtner nimmt die Ware von 8 bis 16 Uhr an.",
            },
            new
            {
                number = "2027-0042", date = "2027-02-11",
                customer = new { company = "Café Brückner", street = "Marktplatz 3", postalCode = "04109", city = "Leipzig" },
                lines = new[] { Line("Tischleuchte Modell Sylt", 1, 79.90m, 0.19m), Line("Leuchtmittel E27, warmweiß", 12, 4.25m, 0.19m) },
            },
            new
            {
                number = "2027-0043", date = "2027-02-28",
                customer = new { company = "Stadtbibliothek Aurich", contact = "Jules Brookvale", street = "Lange Gasse 101", postalCode = "26603", city = "Aurich" },
                customerReference = "Umbau Lesesaal",
                lines = many.ToArray(),
            },
            new
            {
                number = "2027-0044", date = "2027-03-01",
                customer = new { company = "Architekturbüro Nordlicht", street = "Am Deich 7", postalCode = "18055", city = "Rostock" },
                lines = new[] { Line(longName, 14, 1189.00m, 0.19m), Line("Donaudampfschifffahrtselektrizitätenhauptbetriebswerkbauunterbeamtengesellschaftsschild", 1, 45.00m, 0.19m), Line("Pflanzkübel, rund", 3, 64.30m, 0.19m) },
                discount = 0.1m,
            },
            new
            {
                number = "2027-0045", date = "2027-03-15",
                customer = new { company = "Reederei Ohlsen", contact = "Dana Coldwater", street = "Kai 4", postalCode = "24103", city = "Kiel" },
                lines = Array.Empty<object>(),
                note = "Der Auftrag wurde storniert.",
            },
        };
        return JsonSerializer.Serialize(orders, Readable) + "\n";
    }

    /// <summary>75 articles of five groups. No two of a group have the same value, and 13 are below their minimum.</summary>
    public static IEnumerable<string> Stock()
    {
        (string Group, string[] Names)[] groups =
        [
            ("Fasteners", ["Hex bolt", "Wood screw", "Wing nut", "Washer", "Threaded rod"]), ("Lighting", ["Work lamp", "Head lamp", "Bulkhead light"]),
            ("Adhesives", ["Wood glue", "Epoxy", "Sealant"]), ("Hand tools", ["Chisel", "Hammer", "Pliers", "File"]), ("Cable", ["Cable tie", "Ship cable"]),
        ];
        yield return "Article;Name;Group;Quantity;Minimum;Unit price";
        for (int n = 1; n <= 75; n++)
        {
            var (group, names) = groups[n * 3 % 5];
            int quantity = n == 40 ? 0 : n * 131 % 1700 + 3, minimum = n % 11 == 0 || n % 9 == 4 ? quantity + 12 : quantity / 3;
            yield return FormattableString.Invariant($"A-{2000 + n};{names[n % names.Length]} no. {n};{group};{quantity};{minimum};{(n * 77 % 400 + 5) * 0.05m:0.00}");
        }
    }

    /// <summary>63 products of six categories, in the order of their codes. Every price is there once.</summary>
    public static string Products()
    {
        (string Category, string Pack, string[] Names)[] categories =
        [
            ("Black tea", "100 g", ["Assam Gold", "Ceylon Highland", "Darjeeling First Flush", "East Frisian Blend", "Earl Grey with Real Bergamot", "Keemun", "Lapsang Souchong", "Nilgiri", "Yunnan Imperial", "Breakfast Blend", "Rwanda Rukeri"]),
            ("Green tea", "100 g", ["Sencha", "Gyokuro", "Genmaicha", "Gunpowder", "Jasmine Pearls", "Long Jing", "Bancha", "Chun Mee", "Matcha for the Kitchen", "Kukicha", "Mint Green from Morocco"]),
            ("Herbs and fruit", "80 g", ["Peppermint", "Chamomile", "Rooibos Crème Brûlée", "Lemon Verbena", "Hibiscus", "Fennel, Anise and Caraway", "Rosehip", "Apple and Cinnamon Winter Mixture with Pieces of Orange Peel", "Ginger", "Lime Blossom"]),
            ("Coffee", "250 g", ["Ethiopia Sidamo", "Brazil Santos", "House Espresso", "Decaf Peru", "Guatemala Antigua", "Sumatra Mandheling", "Kenya Peaberry", "Colombia Supremo", "Honduras", "India Monsooned"]),
            ("Pots and cups", "each", ["Glass Teapot", "Cast Iron Pot", "Porcelain Cup", "Tea Bowl", "Travel Mug", "Milk Jug", "Samovar, Brass, Hand Made", "Saucer", "Sugar Bowl", "Stoneware Teapot"]),
            ("Accessories", "each", ["Tea Strainer", "Paper Filters", "Tea Timer", "Storage Tin", "Bamboo Whisk", "Cotton Tea Towel", "Measuring Spoon", "Tea Cosy", "Descaler", "Gift Box", "Milk Frother"]),
        ];
        var products = new List<object>();
        for (int n = 0; n < 11; n++)
            for (int c = 0; c < categories.Length; c++)
                if (n < categories[c].Names.Length)
                {
                    int number = products.Count + 1;
                    string name = categories[c].Names[n];
                    decimal price = name.StartsWith("Samovar", StringComparison.Ordinal) ? 1250m : c == 4 ? 14.5m + number * 1.15m : 3.9m + number * 0.35m;
                    products.Add(new { code = $"HT-{3000 + number * 7}", name, category = categories[c].Category, pack = categories[c].Pack, price });
                }
        return JsonSerializer.Serialize(new { shop = "Harbour Tea House", currency = "EUR", validFrom = "2027-04-01", products }, Readable) + "\n";
    }
}
