using Bam.Data.MySql;
using Bam.Data.Tests.Dao;
using Bam.Data.Tests.Helpers;
using Bam.Test;
using Bam.Test.Integration;
using MySql.Data.MySqlClient;

namespace Bam.Data.Tests.Integration;

[IntegrationTestMenu("MySql CRUD should", "my")]
public class MySqlCrudShould : IntegrationTestMenuContainer
{
    private const string ContainerName = "bam-data-test-mysql";
    private const string RootPassword = "BamTest1!";

    private static MySqlDatabase SetupDb()
    {
        // Clear stale connections from previous container
        MySqlConnection.ClearAllPools();

        MySqlDatabase db = new MySqlDatabase("localhost", "bamtest",
            new MySqlCredentials { UserId = "root", Password = RootPassword });

        PodmanContainerHelper.WaitForReady(ContainerName, 60, () =>
        {
            using var conn = new MySqlConnection(db.ConnectionString);
            conn.Open();
            return true;
        });

        EnsureSchemaStatus schemaStatus = db.TryEnsureSchema<TestItem>();
        System.Console.WriteLine($"[mysql] TryEnsureSchema returned: {schemaStatus}");
        db.ExecuteSql("DELETE FROM TestItem");
        return db;
    }

    [IntegrationTest]
    public void CreateAndRetrieve()
    {
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();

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
            because.ItsTrue("plain Contains is unchanged: the default collation ignores case (" + string.Join(",", outcome.PlainDisk) + ")", outcome.PlainDisk.SequenceEqual(new[] { "A", "B" }));
        })
        .SoBeHappy(_ => { })
        .UnlessItFailed();
    }

    [IntegrationTest]
    public void SearchContains()
    {
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();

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
        MySqlDatabase db = SetupDb();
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
                .As<TestItem>("Id is greater than 0", ti => ti?.Id > 0)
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

    private static List<string> Names(TestItemCollection items)
    {
        return items.Select(item => item.Name ?? string.Empty).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private sealed record IgnoringCaseOutcome(List<string> Disk, List<string> PlainDisk, List<string> Percent, List<string> Underscore, List<string> Bang);
}
