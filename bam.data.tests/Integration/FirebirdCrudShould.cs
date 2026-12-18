using Bam.Data.FirebirdSql;
using Bam.Data.Tests.Dao;
using Bam.Data.Tests.Helpers;
using Bam.Test;
using Bam.Test.Integration;
using FirebirdSql.Data.FirebirdClient;

namespace Bam.Data.Tests.Integration;

[IntegrationTestMenu("Firebird CRUD should", "fb")]
public class FirebirdCrudShould : IntegrationTestMenuContainer
{
    private const string ContainerName = "bam-data-test-firebird";
    private const string Password = "BamTest1!";

    private static FirebirdSqlDatabase SetupDb()
    {
        FbConnection.ClearAllPools();

        FirebirdSqlDatabase db = new FirebirdSqlDatabase("localhost", "/firebird/data/bamtest.fdb",
            new FirebirdSqlCredentials { UserId = "SYSDBA", Password = Password });

        PodmanContainerHelper.WaitForReady(ContainerName, 60, () =>
        {
            using var conn = new FbConnection(db.ConnectionString);
            conn.Open();
            return true;
        });

        EnsureSchemaStatus schemaStatus = db.TryEnsureSchema<TestItem>();
        System.Console.WriteLine($"[firebird] TryEnsureSchema returned: {schemaStatus}");
        db.ExecuteSql("DELETE FROM \"TestItem\"");
        return db;
    }

    [IntegrationTest]
    public void CreateAndRetrieve()
    {
        FirebirdSqlDatabase db = SetupDb();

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
    public void UpdateExisting()
    {
        FirebirdSqlDatabase db = SetupDb();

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
        FirebirdSqlDatabase db = SetupDb();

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

    [IntegrationTest]
    public void SearchByExactMatch()
    {
        FirebirdSqlDatabase db = SetupDb();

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
        FirebirdSqlDatabase db = SetupDb();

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
            because.ItsTrue("plain Contains is unchanged: LIKE respects case (" + string.Join(",", outcome.PlainDisk) + ")", outcome.PlainDisk.SequenceEqual(Array.Empty<string>()));
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void SearchContains()
    {
        FirebirdSqlDatabase db = SetupDb();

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
        FirebirdSqlDatabase db = SetupDb();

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
        FirebirdSqlDatabase db = SetupDb();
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
    public void ReportToleratedSchemaFailures()
    {
        FirebirdSqlDatabase db = SetupDb();

        When.A<FirebirdSqlDatabase>("runs a schema script whose two statements both fail because the table exists", () => db, database =>
        {
            int reported = 0;
            EventHandler count = (sender, args) => reported++;
            database.CommandException += count;
            bool threw = false;
            try
            {
                database.ExecuteSchemaScript(new SqlStringBuilder("CREATE TABLE \"TestItem\" (\"Id\" BIGINT);\nCREATE TABLE \"TestItem\" (\"Id\" BIGINT)"));
            }
            catch (FbException)
            {
                threw = true;
            }
            finally
            {
                database.CommandException -= count;
            }
            return new ToleratedOutcome(threw, reported);
        })
        .TheTest
        .ShouldPass<ToleratedOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the schema script tolerates the failures (threw: {outcome.Threw})", !outcome.Threw);
            because.ItsTrue($"each failure is reported through CommandException ({outcome.Reported})", outcome.Reported == 2);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record ToleratedOutcome(bool Threw, int Reported);

    private static List<string> Names(TestItemCollection items)
    {
        return items.Select(item => item.Name ?? string.Empty).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private sealed record IgnoringCaseOutcome(List<string> Disk, List<string> PlainDisk, List<string> Percent, List<string> Underscore, List<string> Bang);
}
