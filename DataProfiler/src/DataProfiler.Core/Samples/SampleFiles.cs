using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using DataProfiler.Core.Import;
using Parquet.Serialization;

namespace DataProfiler.Core.Samples;

/// <summary>
/// Writes made-up sample files, each messy in its own way, so the app can be tried
/// without real data. Every name, company and number here is fictional.
/// </summary>
public static class SampleFiles
{
    public sealed record SampleInfo(string FileName, string Title, string Description);

    public static readonly IReadOnlyList<SampleInfo> All =
    [
        new("sales-messy.csv", "Sales orders (messy CSV)", "Title rows above the header, rupee amounts with Indian commas, duplicates, mixed spellings and a dip in March 2026."),
        new("employee-roster.xlsx", "Employee roster (Excel)", "A title block, merged department cells, a formula error and real Excel dates."),
        new("support-tickets-us.csv", "Support tickets (US export)", "Windows-1252 text, semicolons, US month-first dates and satisfaction scores."),
        new("customers.json", "Customers (nested JSON)", "Records wrapped inside an object, with nested address fields and tag lists."),
        new("inventory.xml", "Inventory (XML)", "Repeating <item> elements with attributes and nested stock levels."),
        new("sensor-readings.parquet", "Sensor readings (Parquet, 300k rows)", "Big enough to be sampled, with related measures and a few faulty readings."),
    ];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void WriteAll(string folder)
    {
        Directory.CreateDirectory(folder);
        WriteSalesCsv(Path.Combine(folder, "sales-messy.csv"));
        WriteRosterXlsx(Path.Combine(folder, "employee-roster.xlsx"));
        WriteTicketsCsv(Path.Combine(folder, "support-tickets-us.csv"));
        WriteCustomersJson(Path.Combine(folder, "customers.json"));
        WriteInventoryXml(Path.Combine(folder, "inventory.xml"));
        WriteSensorParquet(Path.Combine(folder, "sensor-readings.parquet"));
    }

    /// <summary>Writes one sample by file name and returns its path.</summary>
    public static string Write(string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);
        switch (fileName)
        {
            case "sales-messy.csv": WriteSalesCsv(path); break;
            case "employee-roster.xlsx": WriteRosterXlsx(path); break;
            case "support-tickets-us.csv": WriteTicketsCsv(path); break;
            case "customers.json": WriteCustomersJson(path); break;
            case "inventory.xml": WriteInventoryXml(path); break;
            case "sensor-readings.parquet": WriteSensorParquet(path); break;
            default: throw new ArgumentException($"Unknown sample '{fileName}'.", nameof(fileName));
        }
        return path;
    }

    private static string Rupees(double v)
    {
        var c = (CultureInfo)Inv.Clone();
        c.NumberFormat.NumberGroupSizes = [3, 2];
        return "₹" + v.ToString("N2", c);
    }

    private static string Csv(string s) => s.Contains(',') || s.Contains('"') || s.Contains(';') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    // ---------------------------------------------------------------- sales

    public static void WriteSalesCsv(string path)
    {
        var rnd = new Random(7);
        string[] regions = ["East", "West", "North", "South"];
        (string Product, string Category, double Price)[] products =
        [
            ("Laptop Pro 14", "Computers", 78000), ("Laptop Air 13", "Computers", 62000), ("Desktop Tower", "Computers", 54000),
            ("27\" Monitor", "Displays", 21000), ("24\" Monitor", "Displays", 13500), ("Wireless Mouse", "Accessories", 900),
            ("Mechanical Keyboard", "Accessories", 4200), ("USB-C Dock", "Accessories", 8800), ("Noise-cancelling Headset", "Audio", 11500),
            ("Conference Speaker", "Audio", 16500), ("Office Chair", "Furniture", 14500), ("Standing Desk", "Furniture", 32000),
        ];
        string[] customers = Enumerable.Range(1, 60).Select(i => $"{Pick(rnd, ["Aster", "Banyan", "Cedar", "Deodar", "Elm", "Ficus", "Gulmohar", "Hibiscus", "Ixora", "Jasmine"])} {Pick(rnd, ["Traders", "Systems", "Retail", "Labs", "Foods", "Logistics"])} {i:00}").ToArray();
        string[] reps = ["Ananya Rao", "Vikram Shah", "Meera Iyer", "Rohan Das", "Priya Nair", "Arjun Mehta"];
        string[] status = ["Delivered", "Delivered", "Delivered", "Delivered", "Shipped", "Cancelled", "Returned"];

        var lines = new List<string>
        {
            "Northwind Bazaar (fictional) - sales order extract",
            "Generated on 19/11/2026 by Reporting Bot",
            "",
            "Order ID,Order Date,Customer,Region,Product,Category,Quantity,Unit Price,Discount %,Amount,Sales Rep,Customer Email,Status",
        };

        var rows = new List<string>();
        var id = 100000;
        for (var month = new DateTime(2025, 1, 1); month <= new DateTime(2026, 11, 1); month = month.AddMonths(1))
        {
            var days = month == new DateTime(2026, 11, 1) ? 18 : DateTime.DaysInMonth(month.Year, month.Month);
            var baseOrders = 230 + (month.Year - 2025) * 12 * 6 + month.Month * 6; // steady growth
            for (var k = 0; k < baseOrders; k++)
            {
                var region = regions[rnd.Next(regions.Length)];
                // The March 2026 dip: East loses most of its orders that month.
                if (month == new DateTime(2026, 3, 1) && region == "East" && rnd.NextDouble() < 0.8) continue;
                if (month == new DateTime(2026, 3, 1) && rnd.NextDouble() < 0.08) continue;
                var day = rnd.Next(1, days + 1);
                var date = new DateTime(month.Year, month.Month, day);
                var p = products[Weighted(rnd, products.Length)];
                var qty = Math.Max(1, (int)Math.Round(Normal(rnd, p.Price > 20000 ? 2 : 6, p.Price > 20000 ? 1.2 : 3)));
                var price = p.Price * (0.95 + rnd.NextDouble() * 0.1);
                var discount = Pick(rnd, new[] { 0, 0, 0, 5, 5, 10, 12.5, 15 });
                var amount = qty * price * (1 - discount / 100);
                var st = status[rnd.Next(status.Length)];
                if (st == "Returned" && rnd.NextDouble() < 0.4) { qty = -qty; amount = -amount; }

                var regionText = region;
                var roll = rnd.NextDouble();
                if (roll < 0.03) regionText = region.ToLowerInvariant() + " ";
                else if (roll < 0.05) regionText = region.ToUpperInvariant();

                var amountText = Rupees(Math.Round(amount, 2));
                roll = rnd.NextDouble();
                if (roll < 0.002) amountText = Rupees(Math.Round(amount * 100, 2)); // extra zeros typed in
                else if (roll < 0.006) amountText = Pick(rnd, new[] { "TBC", "pending", "N/A", "twelve thousand" });

                var rep = rnd.NextDouble() < 0.12 ? "" : reps[rnd.Next(reps.Length)];
                var customer = customers[(int)Math.Min(customers.Length - 1, Math.Floor(Math.Pow(rnd.NextDouble(), 2.2) * customers.Length))];
                var email = rnd.NextDouble() < 0.06 ? Pick(rnd, new[] { "N/A", "-", "" }) : $"buyer{Array.IndexOf(customers, customer) + 1:00}@example.com";
                var dateText = date.ToString("dd/MM/yyyy", Inv);
                if (rnd.NextDouble() < 0.0008) dateText = date.AddYears(1).ToString("dd/MM/yyyy", Inv); // a future year typo

                rows.Add(string.Join(",", $"SO-{id++}", dateText, Csv(customer), regionText, Csv(p.Product), p.Category, qty.ToString(Inv),
                    Csv(Rupees(Math.Round(price, 2))), discount.ToString(Inv), Csv(amountText), rep, email, st));
            }
        }
        // Exact duplicate rows, as a double-run extract would produce.
        for (var i = 0; i < 45; i++) rows.Insert(rnd.Next(rows.Count), rows[rnd.Next(rows.Count)]);
        lines.AddRange(rows);
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    // ---------------------------------------------------------------- roster

    public static void WriteRosterXlsx(string path)
    {
        var rnd = new Random(11);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Roster");
        ws.Cell(1, 1).Value = "Fictional Co. Pvt Ltd - Employee roster";
        ws.Range(1, 1, 1, 9).Merge().Style.Font.SetBold().Font.SetFontSize(14);
        ws.Cell(2, 1).Value = "As at 30 Nov 2026 - made-up data for demonstration";
        ws.Range(2, 1, 2, 9).Merge();

        string[] headers = ["Department", "Employee ID", "Name", "Designation", "Location", "Date of Joining", "Annual CTC", "Rating", "Work Mode"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(4, i + 1).Value = headers[i];
        ws.Range(4, 1, 4, headers.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DEECF9"));

        (string Dept, int Count, double Base)[] depts = [("Engineering", 42, 1800000), ("Finance", 14, 1200000), ("HR", 9, 950000), ("Operations", 30, 700000), ("Sales", 25, 1000000)];
        string[] first = ["Aarav", "Diya", "Kabir", "Isha", "Reyansh", "Saanvi", "Vivaan", "Anika", "Aditya", "Myra", "Arnav", "Kiara", "Ishaan", "Tara", "Dev", "Nisha"];
        string[] last = ["Sharma", "Banerjee", "Kulkarni", "Reddy", "Ghosh", "Menon", "Joshi", "Bose", "Pillai", "Kapoor"];
        string[] locations = ["Kolkata", "Bengaluru", "Pune", "Hyderabad", "Chennai"];
        var row = 5;
        var empId = 5001;
        foreach (var (dept, count, baseCtc) in depts)
        {
            var start = row;
            for (var i = 0; i < count; i++)
            {
                ws.Cell(row, 2).Value = $"E{empId++}";
                ws.Cell(row, 3).Value = $"{first[rnd.Next(first.Length)]} {last[rnd.Next(last.Length)]}";
                var level = rnd.Next(3);
                ws.Cell(row, 4).Value = level switch { 0 => "Associate", 1 => "Senior Associate", _ => "Lead" };
                var loc = locations[rnd.Next(locations.Length)];
                ws.Cell(row, 5).Value = rnd.NextDouble() < 0.06 ? loc.ToUpperInvariant() : loc;
                ws.Cell(row, 6).Value = new DateTime(2016, 1, 1).AddDays(rnd.Next(0, 3900));
                ws.Cell(row, 6).Style.DateFormat.Format = "dd-mmm-yyyy";
                ws.Cell(row, 7).Value = Math.Round(baseCtc * (1 + level * 0.45) * (0.85 + rnd.NextDouble() * 0.3) / 1000) * 1000;
                ws.Cell(row, 7).Style.NumberFormat.Format = "#,##0";
                if (rnd.NextDouble() < 0.1) ws.Cell(row, 8).Value = "";
                else ws.Cell(row, 8).Value = Math.Clamp(Math.Round(Normal(rnd, 3.4, 0.8)), 1, 5);
                ws.Cell(row, 9).Value = Pick(rnd, new[] { "Hybrid", "Hybrid", "Office", "Remote" });
                row++;
            }
            ws.Cell(start, 1).Value = dept;
            ws.Range(start, 1, row - 1, 1).Merge().Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        }
        ws.Cell(row - 3, 7).FormulaA1 = "1/0"; // a broken formula
        ws.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    // ---------------------------------------------------------------- tickets

    public static void WriteTicketsCsv(string path)
    {
        var rnd = new Random(23);
        string[] cats = ["Network", "Email", "Hardware", "Access", "Software", "Printing"];
        string[] agents = ["José Martín", "Zoë Clarke", "Renée Dubois", "Sam Patel", "Chloé Bernard", "Mark Lee"];
        var lines = new List<string> { "Ticket Number;Opened;Closed;Category;Priority;Agent;Resolution Hours;Satisfaction;Channel;Summary" };
        var start = new DateTime(2026, 1, 5, 8, 0, 0);
        for (var i = 0; i < 2400; i++)
        {
            var opened = start.AddMinutes(rnd.Next(0, 60 * 24 * 300));
            var priority = Pick(rnd, new[] { "P1", "P2", "P3", "P3", "P4", "P4", "P4" });
            var baseHours = priority switch { "P1" => 3, "P2" => 9, "P3" => 26, _ => 60 };
            var hours = Math.Max(0.2, Normal(rnd, baseHours, baseHours * 0.5));
            var closed = rnd.NextDouble() < 0.07 ? (DateTime?)null : opened.AddHours(hours);
            var sat = closed is null || rnd.NextDouble() < 0.35 ? "" : Math.Clamp(Math.Round(5.4 - hours / 25 + Normal(rnd, 0, 0.7)), 1, 5).ToString(Inv);
            var cat = cats[rnd.Next(cats.Length)];
            lines.Add(string.Join(";", $"INC{700000 + i}", opened.ToString("MM/dd/yyyy HH:mm", Inv), closed?.ToString("MM/dd/yyyy HH:mm", Inv) ?? "",
                cat, priority, agents[rnd.Next(agents.Length)], closed is null ? "" : hours.ToString("0.0", Inv), sat,
                Pick(rnd, new[] { "Portal", "Email", "Phone", "Chat" }), $"{cat} issue reported by user {rnd.Next(100, 999)}"));
        }
        File.WriteAllLines(path, lines, TextEncodingDetector.Windows1252);
    }

    // ---------------------------------------------------------------- customers

    public static void WriteCustomersJson(string path)
    {
        var rnd = new Random(31);
        string[] cities = ["Kolkata", "Mumbai", "Delhi", "Bengaluru", "Chennai", "Hyderabad", "Pune", "Jaipur"];
        string[] plans = ["Free", "Basic", "Pro", "Enterprise"];
        var customers = new List<object>();
        for (var i = 1; i <= 1500; i++)
        {
            var plan = plans[Weighted(rnd, plans.Length)];
            var ltv = plan switch { "Free" => 0, "Basic" => 2400, "Pro" => 9800, _ => 64000 } * (0.5 + rnd.NextDouble() * 1.5);
            customers.Add(new Dictionary<string, object?>
            {
                ["id"] = $"C-{i:00000}",
                ["name"] = $"Customer {i}",
                ["email"] = rnd.NextDouble() < 0.04 ? null : $"customer{i}@example.org",
                ["plan"] = plan,
                ["active"] = rnd.NextDouble() < 0.82,
                ["signup_date"] = new DateTime(2023, 1, 1).AddDays(rnd.Next(0, 1400)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv),
                ["lifetime_value"] = Math.Round(ltv, 2),
                ["address"] = new Dictionary<string, object?> { ["city"] = cities[rnd.Next(cities.Length)], ["pin"] = (700001 + rnd.Next(0, 99999)).ToString(Inv) },
                ["tags"] = Enumerable.Range(0, rnd.Next(0, 3)).Select(_ => Pick(rnd, new[] { "newsletter", "beta", "partner", "vip" })).Distinct().ToArray(),
            });
        }
        var doc = new Dictionary<string, object?>
        {
            ["meta"] = new Dictionary<string, object?> { ["source"] = "Fictional CRM export", ["generated"] = "2026-11-30" },
            ["data"] = new Dictionary<string, object?> { ["customers"] = customers },
        };
        File.WriteAllText(path, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
    }

    // ---------------------------------------------------------------- inventory

    public static void WriteInventoryXml(string path)
    {
        var rnd = new Random(41);
        string[] warehouses = ["KOL-1", "BLR-2", "PNQ-1"];
        string[] kinds = ["Cable", "Adapter", "Toner", "Battery", "Charger", "Router", "Switch"];
        var items = new XElement("items");
        for (var i = 1; i <= 800; i++)
        {
            var kind = kinds[rnd.Next(kinds.Length)];
            var reorder = rnd.Next(10, 60);
            var onHand = rnd.NextDouble() < 0.12 ? rnd.Next(0, reorder) : rnd.Next(reorder, reorder * 6);
            items.Add(new XElement("item",
                new XAttribute("sku", $"SKU-{i:0000}"),
                new XAttribute("warehouse", warehouses[rnd.Next(warehouses.Length)]),
                new XElement("name", $"{kind} model {rnd.Next(100, 999)}"),
                new XElement("category", kind),
                new XElement("stock", new XElement("on_hand", onHand), new XElement("reorder_level", reorder)),
                new XElement("unit_cost", Math.Round(kind switch { "Router" => 3200, "Switch" => 5400, "Toner" => 2100, _ => 450 } * (0.8 + rnd.NextDouble() * 0.4), 2).ToString(Inv)),
                new XElement("last_counted", new DateTime(2026, 6, 1).AddDays(rnd.Next(0, 170)).ToString("yyyy-MM-dd", Inv))));
        }
        new XDocument(new XElement("inventory", new XAttribute("generated", "2026-11-30"), items)).Save(path);
    }

    // ---------------------------------------------------------------- sensors

    public sealed class SensorReading
    {
        public DateTime Timestamp { get; set; }
        public string DeviceId { get; set; } = "";
        public string Site { get; set; } = "";
        public double TemperatureC { get; set; }
        public double HumidityPct { get; set; }
        public double PowerKw { get; set; }
        public string Status { get; set; } = "";
    }

    public static void WriteSensorParquet(string path)
    {
        var rnd = new Random(53);
        string[] sites = ["Plant A", "Plant B", "Warehouse"];
        var list = new List<SensorReading>(300_000);
        var start = new DateTime(2026, 5, 1);
        for (var i = 0; i < 300_000; i++)
        {
            var ts = start.AddSeconds(i * 52.0);
            var hourAngle = (ts.Hour + ts.Minute / 60.0) / 24 * Math.PI * 2;
            var temp = 27 + 5 * Math.Sin(hourAngle - 1.6) + Normal(rnd, 0, 1.1);
            var hum = Math.Clamp(78 - (temp - 27) * 3.2 + Normal(rnd, 0, 4), 10, 100);
            var power = Math.Max(0, 40 + (temp - 27) * 2.6 + Normal(rnd, 0, 3));
            var status = "OK";
            if (rnd.NextDouble() < 0.0006) { temp = 850; status = "FAULT"; } // a sensor glitch
            list.Add(new SensorReading
            {
                Timestamp = ts,
                DeviceId = $"DEV-{rnd.Next(1, 41):00}",
                Site = sites[rnd.Next(sites.Length)],
                TemperatureC = Math.Round(temp, 2),
                HumidityPct = Math.Round(hum, 1),
                PowerKw = Math.Round(power, 2),
                Status = status,
            });
        }
        using var fs = File.Create(path);
        ParquetSerializer.SerializeAsync(list, fs).GetAwaiter().GetResult();
    }

    // ---------------------------------------------------------------- helpers

    private static T Pick<T>(Random rnd, T[] items) => items[rnd.Next(items.Length)];

    /// <summary>Picks an index with earlier items more likely.</summary>
    private static int Weighted(Random rnd, int count) => Math.Min(count - 1, (int)(Math.Pow(rnd.NextDouble(), 1.6) * count));

    private static double Normal(Random rnd, double mean, double sd)
    {
        var u1 = 1.0 - rnd.NextDouble();
        var u2 = rnd.NextDouble();
        return mean + sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
