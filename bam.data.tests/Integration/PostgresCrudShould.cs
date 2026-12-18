using Bam.Data.Npgsql;
using Bam.Data.Postgres;
using Bam.Data.Tests.Dao;
using Bam.Data.Tests.Helpers;
using Bam.Test;
using Bam.Test.Integration;
using Npgsql;

namespace Bam.Data.Tests.Integration;

[IntegrationTestMenu("Postgres CRUD should", "pg")]
public class PostgresCrudShould : IntegrationTestMenuContainer
{
    private const string ContainerName = "bam-data-test-postgres";
    private const string Password = "BamTest1!";

    private static PostgresDatabase SetupDb()
    {
        // Clear stale connections from previous container
        NpgsqlConnection.ClearAllPools();

        PostgresDatabase db = new PostgresDatabase("localhost", "bamtest",
            new NpgsqlCredentials { UserId = "postgres", Password = Password });

        PodmanContainerHelper.WaitForReady(ContainerName, 60, () =>
        {
            using var conn = new NpgsqlConnection(db.ConnectionString);
            conn.Open();
            return true;
        });

        EnsureSchemaStatus schemaStatus = db.TryEnsureSchema<TestItem>();
        System.Console.WriteLine($"[postgres] TryEnsureSchema returned: {schemaStatus}");
        db.ExecuteSql("DELETE FROM TestItem");
        return db;
    }

    [IntegrationTest]
    public void CreateAndRetrieve()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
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
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void StoreAKeyPastThe32BitRange()
    {
        PostgresDatabase db = SetupDb();
        db.ExecuteSql("DROP TABLE IF EXISTS TestItem");
        PostgresDatabase fresh = new PostgresDatabase("localhost", "bamtest",
            new NpgsqlCredentials { UserId = "postgres", Password = Password });
        fresh.TryEnsureSchema<TestItem>();

        After.Setup(reg => reg.Set<IDatabase>(fresh))
        .When<IDatabase>("stores and loads a TestItem whose key is past 2^31", (database, reg) =>
        {
            string idType;
            using (NpgsqlConnection conn = new NpgsqlConnection(fresh.ConnectionString))
            {
                conn.Open();
                using NpgsqlCommand typeQuery = new NpgsqlCommand("SELECT data_type FROM information_schema.columns WHERE table_name = 'testitem' AND column_name = 'Id'", conn);
                idType = (string)typeQuery.ExecuteScalar()!;
                using NpgsqlCommand bump = new NpgsqlCommand("SELECT setval(pg_get_serial_sequence('testitem', 'Id'), 3000000000)", conn);
                bump.ExecuteScalar();
            }

            TestItem item = new TestItem(database) { Name = "Past int32", Quantity = 1, Price = 1m, IsActive = true, Created = DateTime.Now };
            item.Save(database);
            ulong savedId = item.Id!.Value;
            TestItem? loaded = TestItem.GetById(savedId, fresh);
            return new WideKeyOutcome(idType, savedId, loaded?.Name);
        })
        .TheTest
        .ShouldPass<WideKeyOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the Id column is bigint ({outcome.IdType})", outcome.IdType == "bigint");
            because.ItsTrue($"the saved Id is past int.MaxValue ({outcome.SavedId})", outcome.SavedId > int.MaxValue);
            because.ItsTrue("the item loads back by that Id", outcome.LoadedName == "Past int32");
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    private sealed record WideKeyOutcome(string IdType, ulong SavedId, string? LoadedName);

    [IntegrationTest]
    public void UpdateExisting()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("updates an existing TestItem", (database) =>
        {
            TestItem item = new TestItem(database) { Name = "Original" };
            item.Save(database);
            item.Name = "Updated";
            item.Save(database);
            return TestItem.GetById(item.Id!.Value, database)!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItem>("has updated Name", ti => ti?.Name == "Updated");
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void DeleteExisting()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("deletes an existing TestItem", (database) =>
        {
            TestItem item = new TestItem(database) { Name = "ToDelete" };
            item.Save(database);
            ulong savedId = item.Id!.Value;
            item.Delete(database);
            return TestItem.GetById(savedId, database)!;
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.ItsTrue("item is null after delete", because.Result == null);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    /// <summary>
    /// bam.data#83: a database built from a connection string, as bam.data.repositories' DatabaseFactory builds it,
    /// quotes columns for Postgres, so a Where runs instead of failing with <c>syntax error at or near "["</c>.
    /// </summary>
    [IntegrationTest]
    public void SearchFromADatabaseBuiltFromAConnectionString()
    {
        PostgresDatabase seeded = SetupDb();
        NpgsqlDatabase fromConnectionString = new NpgsqlDatabase(seeded.ConnectionString!);

        After.Setup(reg => reg.Set<IDatabase>(fromConnectionString))
        .When<IDatabase>("searches by Name through a database built from a connection string", (database) =>
        {
            new TestItem(seeded) { Name = "Gamma" }.Save(seeded);
            new TestItem(seeded) { Name = "Delta" }.Save(seeded);
            return TestItem.Where(c => c.Name == "Gamma", database);
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 1 match", col => col?.Count == 1);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void SearchByExactMatch()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("searches by exact Name match", (database) =>
        {
            new TestItem(database) { Name = "Alpha" }.Save(database);
            new TestItem(database) { Name = "Beta" }.Save(database);
            new TestItem(database) { Name = "Alpha" }.Save(database);
            return TestItem.Where(c => c.Name == "Alpha", database);
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches", col => col?.Count == 2);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void SearchContainsIgnoringCase()
    {
        PostgresDatabase db = SetupDb();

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
            because.ItsTrue("plain Contains is unchanged: Postgres's LIKE respects case (" + string.Join(",", outcome.PlainDisk) + ")", outcome.PlainDisk.Count == 0);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void OrderTiesByFurtherColumnsEachWithItsOwnDirection()
    {
        PostgresDatabase db = SetupDb();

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
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void SearchContains()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("searches by Description Contains", (database) =>
        {
            new TestItem(database) { Name = "A", Description = "This is a test item" }.Save(database);
            new TestItem(database) { Name = "B", Description = "Another test thing" }.Save(database);
            new TestItem(database) { Name = "C", Description = "Something else" }.Save(database);
            return TestItem.Where(c => c.Description.Contains("test"), database);
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 2 matches", col => col?.Count == 2);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void BatchCreateAndRetrieveAll()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("batch creates 10 items and retrieves all", (database) =>
        {
            for (int i = 0; i < 10; i++)
            {
                new TestItem(database) { Name = $"Item_{i}" }.Save(database);
            }
            return TestItem.LoadAll(database);
        })
        .TheTest
        .ShouldPass(because =>
        {
            because.TheResult.IsNotNull()
                .As<TestItemCollection>("has 10 items", col => col?.Count == 10);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void CreateWithAllColumnTypes()
    {
        PostgresDatabase db = SetupDb();
        DateTime testDate = new DateTime(2025, 6, 15, 10, 30, 0);

        After.Setup(reg => reg.Set<IDatabase>(db))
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
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void StoreTextLongerThan4000Characters()
    {
        PostgresDatabase db = SetupDb();

        After.Setup(reg => reg.Set<IDatabase>(db))
        .When<IDatabase>("stores and reads back 10,000 characters in a Text column (bam.generators#44)", (database, reg) =>
        {
            NpgsqlSqlStringBuilder builder = new NpgsqlSqlStringBuilder();
            string column = builder.GetColumnDefinition(new ColumnAttribute { Name = "StackTrace", DbDataType = "Text", MaxLength = "", AllowNull = true });
            string longText = new string('x', 10000);
            using NpgsqlConnection conn = new NpgsqlConnection(db.ConnectionString);
            conn.Open();
            using (NpgsqlCommand create = new NpgsqlCommand($"DROP TABLE IF EXISTS TextColumnProbe; CREATE TABLE TextColumnProbe ({column})", conn))
            {
                create.ExecuteNonQuery();
            }
            using (NpgsqlCommand insert = new NpgsqlCommand("INSERT INTO TextColumnProbe (\"StackTrace\") VALUES (@value)", conn))
            {
                insert.Parameters.AddWithValue("value", longText);
                insert.ExecuteNonQuery();
            }
            using NpgsqlCommand read = new NpgsqlCommand("SELECT \"StackTrace\", (SELECT data_type FROM information_schema.columns WHERE table_name = 'textcolumnprobe' AND column_name = 'StackTrace') FROM TextColumnProbe", conn);
            using NpgsqlDataReader reader = read.ExecuteReader();
            reader.Read();
            TextProbeOutcome outcome = new TextProbeOutcome(reader.GetString(0).Length, reader.GetString(1));
            reader.Close();
            using NpgsqlCommand drop = new NpgsqlCommand("DROP TABLE TextColumnProbe", conn);
            drop.ExecuteNonQuery();
            return outcome;
        })
        .TheTest
        .ShouldPass<TextProbeOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the column is text ({outcome.DataType})", outcome.DataType == "text");
            because.ItsTrue($"all 10,000 characters come back ({outcome.Length})", outcome.Length == 10000);
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    private sealed record TextProbeOutcome(int Length, string DataType);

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
