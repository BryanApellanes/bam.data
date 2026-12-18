using Bam.Data.SQLite;
using Bam.Data.Tests.Dao;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

[UnitTestMenu("Dao CRUD should", "dc")]
public class DaoCrudShould : UnitTestMenuContainer
{
    private static string GetTempDbDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static SQLiteDatabase SetupDb()
    {
        string dir = GetTempDbDir();
        SQLiteDatabase db = new SQLiteDatabase(dir, "BamDataTest");
        db.TryEnsureSchema<TestItem>();
        return db;
    }

    private static void CleanupDb(SQLiteDatabase db)
    {
        try
        {
            string dir = Path.GetDirectoryName(db.DatabaseFile?.FullName) ?? string.Empty;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch
        {
            // best effort cleanup
        }
    }

    [UnitTest]
    public void CreateAndRetrieve()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("creates and retrieves a TestItem", (database, reg) =>
        {
            TestItem item = new TestItem(database)
            {
                Name = "Widget",
                Description = "A test widget",
                Quantity = 10,
                Price = 19.99m,
                IsActive = true,
                Created = DateTime.Now
            };
            item.Save(database);

            return item.Id!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            ulong? savedId = (ulong?)because.Result;
            because.ItsTrue("Id was assigned", savedId.HasValue && savedId.Value > 0);

            TestItem? loaded = TestItem.GetById(savedId!.Value, db);
            because.ItsTrue("loaded item is not null", loaded != null);
            because.ItsTrue("Name matches", loaded?.Name == "Widget");
            because.ItsTrue("Description matches", loaded?.Description == "A test widget");
            because.ItsTrue("Quantity matches", loaded?.Quantity == 10);
            because.ItsTrue("IsActive matches", loaded?.IsActive == true);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void UpdateExisting()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("updates an existing TestItem", (database) =>
        {
            TestItem item = new TestItem(database) { Name = "Original" };
            item.Save(database);

            item.Name = "Updated";
            item.Save(database);

            TestItem? reloaded = TestItem.GetById(item.Id!.Value, database);
            return reloaded!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItem>("has updated Name", ti => ti?.Name == "Updated");
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void DeleteExisting()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("deletes an existing TestItem", (database) =>
        {
            TestItem item = new TestItem(database) { Name = "ToDelete" };
            item.Save(database);
            ulong savedId = item.Id!.Value;

            item.Delete(database);

            TestItem? afterDelete = TestItem.GetById(savedId, database);
            return afterDelete!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.ItsTrue("item is null after delete", because.Result == null);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchByExactMatch()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches by exact Name match", (database) =>
        {
            new TestItem(database) { Name = "Alpha" }.Save(database);
            new TestItem(database) { Name = "Beta" }.Save(database);
            new TestItem(database) { Name = "Alpha" }.Save(database);

            var results = TestItem.Where(c => c.Name == "Alpha", database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches", col => col?.Count == 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchStartsWith()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches by Name StartsWith", (database) =>
        {
            new TestItem(database) { Name = "Widget-A" }.Save(database);
            new TestItem(database) { Name = "Widget-B" }.Save(database);
            new TestItem(database) { Name = "Gadget-C" }.Save(database);

            var results = TestItem.Where(c => c.Name.StartsWith("Wid"), database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches", col => col?.Count == 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchEndsWith()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches by Name EndsWith", (database) =>
        {
            new TestItem(database) { Name = "Widget" }.Save(database);
            new TestItem(database) { Name = "Gadget" }.Save(database);
            new TestItem(database) { Name = "Trinket" }.Save(database);

            var results = TestItem.Where(c => c.Name.EndsWith("get"), database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches (Widget, Gadget)", col => col?.Count == 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchContainsIgnoringCase()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("searches Description ignoring case, with LIKE wildcards in the text", (database) =>
        {
            new TestItem(database) { Name = "A", Description = "Disk {0} is full" }.Save(database);
            new TestItem(database) { Name = "B", Description = "DISK warning" }.Save(database);
            new TestItem(database) { Name = "C", Description = "Memory 50% used" }.Save(database);
            new TestItem(database) { Name = "D", Description = "Memory 500 used" }.Save(database);
            new TestItem(database) { Name = "E", Description = "under_score" }.Save(database);
            new TestItem(database) { Name = "F", Description = "underXscore" }.Save(database);
            new TestItem(database) { Name = "G", Description = "bang!x" }.Save(database);
            return new IgnoringCaseOutcome(
                Names(TestItem.Where(c => c.Description.ContainsIgnoringCase("disk"), database)),
                Names(TestItem.Where(c => c.Description.Contains("disk"), database)),
                Names(TestItem.Where(c => c.Description.ContainsIgnoringCase("50%"), database)),
                Names(TestItem.Where(c => c.Description.ContainsIgnoringCase("UNDER_"), database)),
                Names(TestItem.Where(c => c.Description.ContainsIgnoringCase("g!X"), database)));
        })
        .TheTest
        .ShouldPass<IgnoringCaseOutcome>((because, outcome) =>
        {
            because.ItsTrue("\"disk\" finds both ASCII spellings: " + string.Join(",", outcome.Disk), outcome.Disk.SequenceEqual(new[] { "A", "B" }));
            because.ItsTrue("\"50%\" is literal, not a wildcard: " + string.Join(",", outcome.Percent), outcome.Percent.SequenceEqual(new[] { "C" }));
            because.ItsTrue("\"UNDER_\" is literal: " + string.Join(",", outcome.Underscore), outcome.Underscore.SequenceEqual(new[] { "E" }));
            because.ItsTrue("the escape character itself is literal: " + string.Join(",", outcome.Bang), outcome.Bang.SequenceEqual(new[] { "G" }));
            because.ItsTrue("plain Contains is unchanged: SQLite's LIKE already ignores ASCII case (" + string.Join(",", outcome.PlainDisk) + ")", outcome.PlainDisk.SequenceEqual(new[] { "A", "B" }));
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void OrderTiesByFurtherColumnsEachWithItsOwnDirection()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("stores rows whose stored order differs from every expected order, then sorts and pages them by several columns", (database) =>
        {
            Dictionary<string, ulong> ids = new Dictionary<string, ulong>(StringComparer.Ordinal);
            foreach ((string name, int quantity, decimal price) in new[] { ("a", 5, 1.0m), ("b", 9, 2.0m), ("c", 5, 3.0m), ("d", 9, 2.0m), ("e", 5, 1.0m) })
            {
                TestItem item = new TestItem(database) { Name = name, Description = "tie", Quantity = quantity, Price = price };
                item.Save(database);
                ids[name] = item.Id ?? 0;
            }
            OrderBy<TestItemColumns> byCountThenPriceThenId = Order.By<TestItemColumns>(c => c.Quantity, SortOrder.Descending)
                .ThenBy(c => c.Price, SortOrder.Descending)
                .ThenBy(c => c.Id, SortOrder.Ascending);
            OrderBy<TestItemColumns> reversed = Order.By<TestItemColumns>(c => c.Quantity, SortOrder.Ascending)
                .ThenBy(c => c.Price, SortOrder.Ascending)
                .ThenBy(c => c.Id, SortOrder.Descending);
            List<List<string>> pages = Enumerable.Range(0, 5)
                .Select(_ => Ordered(TestItem.Top(3, c => c.Description == "tie", byCountThenPriceThenId, database)))
                .ToList();
            return new TieOutcome(
                ids["a"] < ids["e"] && ids["b"] < ids["d"],
                Ordered(TestItem.Where(c => c.Description == "tie", byCountThenPriceThenId, database)),
                Ordered(TestItem.Where(c => c.Description == "tie", reversed, database)),
                pages,
                Ordered(TestItem.Where(c => c.Description == "tie", Order.By<TestItemColumns>(c => c.Quantity, SortOrder.Descending), database)));
        })
        .TheTest
        .ShouldPass<TieOutcome>((because, outcome) =>
        {
            because.ItsTrue("ids follow stored order", outcome.IdsFollowStoredOrder);
            because.ItsTrue("count desc, price desc, id asc: " + string.Join(",", outcome.Descending), outcome.Descending.SequenceEqual(new[] { "b", "d", "c", "a", "e" }));
            because.ItsTrue("count asc, price asc, id desc: " + string.Join(",", outcome.Ascending), outcome.Ascending.SequenceEqual(new[] { "e", "a", "c", "d", "b" }));
            because.ItsTrue("a three-row page is the same every time: " + string.Join(" | ", outcome.Pages.Select(page => string.Join(",", page))), outcome.Pages.All(page => page.SequenceEqual(new[] { "b", "d", "c" })));
            because.ItsTrue("a single-column order still sorts by that column: " + string.Join(",", outcome.SingleColumn), outcome.SingleColumn.Take(2).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "b", "d" }));
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchContains()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches by Description Contains", (database) =>
        {
            new TestItem(database) { Name = "A", Description = "This is a test item" }.Save(database);
            new TestItem(database) { Name = "B", Description = "Another test thing" }.Save(database);
            new TestItem(database) { Name = "C", Description = "Something else" }.Save(database);

            var results = TestItem.Where(c => c.Description.Contains("test"), database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches", col => col?.Count == 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchDoesntContain()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches by Description DoesntContain", (database) =>
        {
            new TestItem(database) { Name = "A", Description = "This is a test item" }.Save(database);
            new TestItem(database) { Name = "B", Description = "Another test thing" }.Save(database);
            new TestItem(database) { Name = "C", Description = "Something else" }.Save(database);

            var results = TestItem.Where(c => c.Description.DoesntContain("test"), database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 1 match", col => col?.Count == 1);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchMultiCriteria()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches with multiple criteria", (database) =>
        {
            new TestItem(database) { Name = "Widget", IsActive = true, Quantity = 5 }.Save(database);
            new TestItem(database) { Name = "Widget", IsActive = false, Quantity = 3 }.Save(database);
            new TestItem(database) { Name = "Gadget", IsActive = true, Quantity = 7 }.Save(database);

            var results = TestItem.Where(c => c.Name == "Widget" && c.IsActive == true, database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 1 match (active Widget)", col => col?.Count == 1);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void SearchNoResults()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("searches for non-existent value", (database) =>
        {
            new TestItem(database) { Name = "Widget" }.Save(database);

            var results = TestItem.Where(c => c.Name == "DoesNotExist", database);
            return results;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 0 matches", col => col?.Count == 0);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void BatchCreateAndRetrieveAll()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("batch creates 10 items and retrieves all", (database) =>
        {
            for (int i = 0; i < 10; i++)
            {
                new TestItem(database) { Name = $"Item_{i}" }.Save(database);
            }

            var all = TestItem.LoadAll(database);
            return all;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 10 items", col => col?.Count == 10);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void CreateWithAllColumnTypes()
    {
        SQLiteDatabase db = SetupDb();
        DateTime testDate = new DateTime(2025, 6, 15, 10, 30, 0);

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("creates item with all column types populated", (database) =>
        {
            TestItem item = new TestItem(database)
            {
                Name = "AllTypes",
                Description = "Testing all column types",
                Quantity = 42,
                Price = 99.95m,
                IsActive = true,
                Created = testDate
            };
            item.Save(database);

            return TestItem.GetById(item.Id!.Value, database)!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItem>("Name roundtrips", ti => ti?.Name == "AllTypes")
                .As<TestItem>("Description roundtrips", ti => ti?.Description == "Testing all column types")
                .As<TestItem>("Quantity roundtrips", ti => ti?.Quantity == 42)
                .As<TestItem>("Price roundtrips", ti => ti?.Price == 99.95m)
                .As<TestItem>("IsActive roundtrips", ti => ti?.IsActive == true)
                .As<TestItem>("Created roundtrips", ti => ti?.Created != null && Math.Abs((ti.Created!.Value - testDate).TotalSeconds) < 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void CompareStoredKeysWithTheRelationalUlongOperators()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("saves three items, then selects them by key with <, >, <= and >= (bam.data#86)", (database) =>
        {
            ulong[] ids = Enumerable.Range(1, 3).Select(number =>
            {
                TestItem item = new TestItem(database) { Name = "Keyed " + number, Quantity = number, IsActive = true, Created = DateTime.UtcNow };
                item.Save(database);
                return item.Id!.Value;
            }).ToArray();
            ulong first = ids[0];
            ulong middle = ids[1];
            ulong last = ids[2];
            return new KeyComparisonOutcome(
                ids,
                Keys(TestItem.Where(c => c.Id > first, database: database)),
                Keys(TestItem.Where(c => c.Id < last, database: database)),
                Keys(TestItem.Where(c => c.Id >= middle, database: database)),
                Keys(TestItem.Where(c => c.Id <= first, database: database)),
                Keys(TestItem.Where(c => c.Id > last, database: database)),
                Keys(TestItem.Where(c => c.Id > first & c.Id < last, database: database)),
                Keys(TestItem.Where(c => c.Id > ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id >= ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id < ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id <= (ulong)long.MaxValue + 1, database: database)));
        })
        .TheTest
        .ShouldPass<KeyComparisonOutcome>((because, _, outcome) =>
        {
            ulong[] ids = outcome.Ids;
            because.ItsTrue($"> skips the first ({string.Join(",", outcome.After)})", outcome.After.SequenceEqual(new[] { ids[1], ids[2] }));
            because.ItsTrue($"< skips the last ({string.Join(",", outcome.Before)})", outcome.Before.SequenceEqual(new[] { ids[0], ids[1] }));
            because.ItsTrue($">= keeps its bound ({string.Join(",", outcome.FromMiddle)})", outcome.FromMiddle.SequenceEqual(new[] { ids[1], ids[2] }));
            because.ItsTrue($"<= keeps its bound ({string.Join(",", outcome.UpToFirst)})", outcome.UpToFirst.SequenceEqual(new[] { ids[0] }));
            because.ItsTrue($"> the newest key matches nothing ({outcome.AfterLast.Length})", outcome.AfterLast.Length == 0);
            because.ItsTrue($"a range between two keys keeps only what's inside ({string.Join(",", outcome.Between)})", outcome.Between.SequenceEqual(new[] { ids[1] }));
            because.ItsTrue($"> and >= a bound above long.MaxValue match nothing ({outcome.AboveMax.Length}, {outcome.AtOrAboveMax.Length})", outcome.AboveMax.Length == 0 && outcome.AtOrAboveMax.Length == 0);
            because.ItsTrue($"< and <= a bound above long.MaxValue match every row ({outcome.BelowMax.Length}, {outcome.AtOrBelowPastMax.Length})", outcome.BelowMax.SequenceEqual(ids) && outcome.AtOrBelowPastMax.SequenceEqual(ids));
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void CompareStoredKeysWithBoxedUntypedAndOutOfRangeUlongs()
    {
        SQLiteDatabase db = SetupDb();

        After.Setup(reg =>
        {
            reg.Set<IDatabase>(db);
        })
        .When<IDatabase>("saves three items, then selects them by key with boxed ulongs, an untyped filter and values above long.MaxValue (bam.data#93)", (database) =>
        {
            ulong[] ids = Enumerable.Range(1, 3).Select(number =>
            {
                TestItem item = new TestItem(database) { Name = "Boxed " + number, Quantity = number, IsActive = true, Created = DateTime.UtcNow };
                item.Save(database);
                return item.Id!.Value;
            }).ToArray();
            ulong first = ids[0];
            ulong middle = ids[1];
            return new OutOfRangeKeyOutcome(
                ids,
                Keys(TestItem.Where(c => c.Id > (object)ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id < (object)ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id >= (object)middle, database: database)),
                Keys(TestItem.Where(c => c.Id == ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id != ulong.MaxValue, database: database)),
                Keys(TestItem.Where(c => c.Id.In(new[] { first, ulong.MaxValue }), database: database)),
                Keys(TestItem.Where(c => c.Id.In(new[] { ulong.MaxValue }), database: database)),
                Keys(TestItem.Where((WhereDelegate<TestItemColumns>)(c => new QueryFilter("Id") == first), database)),
                Keys(TestItem.Where((WhereDelegate<TestItemColumns>)(c => new QueryFilter("Id") > ulong.MaxValue), database)),
                Keys(TestItem.Where((WhereDelegate<TestItemColumns>)(c => Held(c.Id) > ulong.MaxValue), database)));
        })
        .TheTest
        .ShouldPass<OutOfRangeKeyOutcome>((because, _, outcome) =>
        {
            ulong[] ids = outcome.Ids;
            because.ItsTrue($"> a boxed ulong.MaxValue matches nothing, where it matched every row ({outcome.BoxedAboveMax.Length})", outcome.BoxedAboveMax.Length == 0);
            because.ItsTrue($"< a boxed ulong.MaxValue matches every row ({string.Join(",", outcome.BoxedBelowMax)})", outcome.BoxedBelowMax.SequenceEqual(ids));
            because.ItsTrue($">= a boxed key keeps its bound ({string.Join(",", outcome.BoxedFromMiddle)})", outcome.BoxedFromMiddle.SequenceEqual(new[] { ids[1], ids[2] }));
            because.ItsTrue($"== ulong.MaxValue matches nothing ({outcome.EqualsMax.Length})", outcome.EqualsMax.Length == 0);
            because.ItsTrue($"!= ulong.MaxValue matches every row ({string.Join(",", outcome.NotEqualsMax)})", outcome.NotEqualsMax.SequenceEqual(ids));
            because.ItsTrue($"In with ulong.MaxValue keeps the key in range ({string.Join(",", outcome.InWithMax)})", outcome.InWithMax.SequenceEqual(new[] { ids[0] }));
            because.ItsTrue($"In with only ulong.MaxValue matches nothing ({outcome.InOnlyMax.Length})", outcome.InOnlyMax.Length == 0);
            because.ItsTrue($"an untyped key filter's == finds the row ({string.Join(",", outcome.UntypedEquals)})", outcome.UntypedEquals.SequenceEqual(new[] { ids[0] }));
            because.ItsTrue($"an untyped key filter's > ulong.MaxValue matches nothing ({outcome.UntypedAboveMax.Length})", outcome.UntypedAboveMax.Length == 0);
            because.ItsTrue($"so does a typed one held as a QueryFilter ({outcome.HeldAboveMax.Length})", outcome.HeldAboveMax.Length == 0);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    private static QueryFilter Held(QueryFilter filter) => filter;

    private static ulong[] Keys(TestItemCollection items) => items.Select(item => item.Id!.Value).OrderBy(id => id).ToArray();

    private sealed record KeyComparisonOutcome(ulong[] Ids, ulong[] After, ulong[] Before, ulong[] FromMiddle, ulong[] UpToFirst, ulong[] AfterLast, ulong[] Between,
        ulong[] AboveMax, ulong[] AtOrAboveMax, ulong[] BelowMax, ulong[] AtOrBelowPastMax);

    private sealed record OutOfRangeKeyOutcome(ulong[] Ids, ulong[] BoxedAboveMax, ulong[] BoxedBelowMax, ulong[] BoxedFromMiddle, ulong[] EqualsMax, ulong[] NotEqualsMax,
        ulong[] InWithMax, ulong[] InOnlyMax, ulong[] UntypedEquals, ulong[] UntypedAboveMax, ulong[] HeldAboveMax);

    private static List<string> Names(TestItemCollection items)
    {
        return items.Select(item => item.Name ?? string.Empty).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private sealed record IgnoringCaseOutcome(List<string> Disk, List<string> PlainDisk, List<string> Percent, List<string> Underscore, List<string> Bang);

    private static List<string> Ordered(TestItemCollection items)
    {
        return items.Select(item => item.Name ?? string.Empty).ToList();
    }

    private sealed record TieOutcome(bool IdsFollowStoredOrder, List<string> Descending, List<string> Ascending, List<List<string>> Pages, List<string> SingleColumn);
}
