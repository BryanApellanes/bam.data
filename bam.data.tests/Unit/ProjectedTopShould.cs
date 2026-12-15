using Bam.Data.Npgsql;
using Bam.Data.SQLite;
using Bam.Data.Tests.Dao;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#73: a Top query that reads only some columns, and comes back as Daos that leave the rest alone.
/// </summary>
[UnitTestMenu("Projected Top should", "pt")]
public class ProjectedTopShould : UnitTestMenuContainer
{
    private static SQLiteDatabase SetupDb()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        SQLiteDatabase db = new SQLiteDatabase(dir, "BamDataTest");
        db.TryEnsureSchema<TestItem>();
        foreach (string name in new[] { "alpha", "bravo", "charlie" })
        {
            new TestItem(db) { Name = name, Description = $"long text for {name}", Quantity = 5, IsActive = true }.Save(db);
        }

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
    public void ReadOnlyTheNamedColumnsAndTheKey()
    {
        SQLiteDatabase db = SetupDb();
        When.A<SQLiteDatabase>("reads the top 2 items by name, projecting Name only",
            db,
            database =>
            {
                TestItem[] rows = TestItem.TopProjected(2, c => c.Quantity > 0, new OrderBy<TestItemColumns>(c => c.Name, SortOrder.Descending), database, "Name").ToArray();
                return new ProjectionOutcome(
                    rows.Select(r => r.Name ?? string.Empty).ToArray(),
                    rows.All(r => r.Id.HasValue && r.Id.Value > 0),
                    rows.All(r => r.Description == string.Empty),
                    rows.All(r => r.Quantity is null),
                    rows.All(r => r.DataRow is not null && !r.DataRow.Table.Columns.Contains("Description") && !r.DataRow.Table.Columns.Contains("Quantity")));
            })
        .TheTest
        .ShouldPass<ProjectionOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the cap and order apply ({string.Join(",", outcome.Names)})", outcome.Names.SequenceEqual(new[] { "charlie", "bravo" }));
            because.ItsTrue("the key column is always read", outcome.KeysRead);
            because.ItsTrue("the columns left out are not read at all", outcome.OmittedNotRead);
            because.ItsTrue("and read as a null would: empty text, a null number", outcome.DescriptionsEmpty && outcome.QuantitiesNull);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveTheOmittedColumnsAloneWhenAProjectedRowIsSaved()
    {
        SQLiteDatabase db = SetupDb();
        When.A<SQLiteDatabase>("reads alpha without its Description or Quantity, changes its Name and saves it",
            db,
            database =>
            {
                TestItem projected = TestItem.TopProjected(1, c => c.Name == "alpha", null, database, "Name").Single();
                projected.Name = "alpha-renamed";
                projected.Save(database);
                TestItem reloaded = TestItem.GetById(projected.Id!.Value, database)!;
                return new SaveOutcome(reloaded.Name ?? string.Empty, reloaded.Description, reloaded.Quantity, TestItem.LoadAll(database).Count);
            })
        .TheTest
        .ShouldPass<SaveOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the change is saved ({outcome.Name})", outcome.Name == "alpha-renamed");
            because.ItsTrue($"the omitted text column keeps its value ({outcome.Description})", outcome.Description == "long text for alpha");
            because.ItsTrue($"and so does the omitted number ({outcome.Quantity})", outcome.Quantity == 5);
            because.ItsTrue($"the save updated the row rather than inserting one ({outcome.Rows})", outcome.Rows == 3);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAColumnTheDaoDoesNotHave()
    {
        When.A<SQLiteSqlStringBuilder>("projects a column TestItem doesn't have, and a null name",
            new SQLiteSqlStringBuilder(),
            builder =>
            {
                bool unknown = Throws(() => builder.SelectTop<TestItem>(3, "Name", "Nope"));
                bool nullName = Throws(() => new SQLiteSqlStringBuilder().SelectTop<TestItem>(3, new string[] { null! }));
                return unknown && nullName;
            })
        .TheTest
        .ShouldPass<bool>((because, _, refused) =>
        {
            because.ItsTrue("both are refused", refused);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RenderTheProjectionWithTheProvidersRowCap()
    {
        When.A<SQLiteSqlStringBuilder>("renders a projected Top on SQLite and Postgres, and an empty projection",
            new SQLiteSqlStringBuilder(),
            sqlite =>
            {
                string lite = sqlite.SelectTop<TestItem>(3, "Description", "Name").ToString()!;
                string pg = new NpgsqlSqlStringBuilder().SelectTop<TestItem>(4, "Name").ToString()!;
                string everything = new SQLiteSqlStringBuilder().SelectTop<TestItem>(3, Array.Empty<string>()).ToString()!;
                string whole = new SQLiteSqlStringBuilder().SelectTop<TestItem>(3).ToString()!;
                return new RenderOutcome(lite, pg, everything, whole);
            })
        .TheTest
        .ShouldPass<RenderOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"SQLite reads the key and the named columns in declaration order ({outcome.Sqlite})",
                outcome.Sqlite.StartsWith("SELECT [Id], [Name], [Description] FROM ", StringComparison.Ordinal));
            because.ItsTrue("and nothing else", !outcome.Sqlite.Contains("Quantity", StringComparison.Ordinal));
            because.ItsTrue("with its LIMIT", outcome.Sqlite.TrimEnd().EndsWith("LIMIT 3", StringComparison.Ordinal));
            because.ItsTrue($"Postgres reads the key and Name only ({outcome.Postgres})",
                outcome.Postgres.Contains("\"Id\"", StringComparison.Ordinal) && outcome.Postgres.Contains("\"Name\"", StringComparison.Ordinal) && !outcome.Postgres.Contains("Description", StringComparison.Ordinal));
            because.ItsTrue("with its LIMIT", outcome.Postgres.Contains("LIMIT 4", StringComparison.Ordinal));
            because.ItsTrue("an empty projection is the whole row, as SelectTop<T>(int)", outcome.Everything == outcome.Whole);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private sealed record ProjectionOutcome(string[] Names, bool KeysRead, bool DescriptionsEmpty, bool QuantitiesNull, bool OmittedNotRead);

    private sealed record SaveOutcome(string Name, string? Description, int? Quantity, int Rows);

    private sealed record RenderOutcome(string Sqlite, string Postgres, string Everything, string Whole);
}
