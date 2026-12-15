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
    public void KeepTheUuidOfAProjectedRowWhetherOrNotItChanged()
    {
        SQLiteDatabase db = SetupDb();
        db.TryEnsureSchema<ProjectionUuidItem>();
        When.A<SQLiteDatabase>("reads two Uuid-bearing rows without their Uuid, saves one changed and one unchanged, and reloads both",
            db,
            database =>
            {
                ProjectionUuidItem alpha = new ProjectionUuidItem { Name = "alpha", Notes = "alpha notes" };
                alpha.Save(database);
                ProjectionUuidItem bravo = new ProjectionUuidItem { Name = "bravo", Notes = "bravo notes" };
                bravo.Save(database);
                string alphaUuid = ProjectionUuidItem.Read(database, "alpha").Uuid;
                string bravoUuid = ProjectionUuidItem.Read(database, "bravo").Uuid;

                ProjectionUuidItem changed = ProjectionUuidItem.Read(database, "alpha", "Name");
                changed.Name = "alpha-renamed";
                changed.Save(database);
                ProjectionUuidItem unchanged = ProjectionUuidItem.Read(database, "bravo", "Name");
                unchanged.Save(database);

                ProjectionUuidItem alphaAfter = ProjectionUuidItem.Read(database, "alpha-renamed");
                ProjectionUuidItem bravoAfter = ProjectionUuidItem.Read(database, "bravo");
                return new UuidOutcome(alphaUuid, alphaAfter.Uuid, alphaAfter.Notes, bravoUuid, bravoAfter.Uuid, changed.IsPartiallyLoaded, alphaAfter.IsPartiallyLoaded);
            })
        .TheTest
        .ShouldPass<UuidOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"each row got a Uuid when inserted ({outcome.AlphaBefore}, {outcome.BravoBefore})", Guid.TryParse(outcome.AlphaBefore, out Guid alphaGuid) && Guid.TryParse(outcome.BravoBefore, out Guid bravoGuid));
            because.ItsTrue($"a changed projected row keeps its Uuid ({outcome.AlphaAfter})", outcome.AlphaAfter == outcome.AlphaBefore);
            because.ItsTrue($"and its other omitted column ({outcome.AlphaNotes})", outcome.AlphaNotes == "alpha notes");
            because.ItsTrue($"an unchanged projected row keeps its Uuid too ({outcome.BravoAfter})", outcome.BravoAfter == outcome.BravoBefore);
            because.ItsTrue("a projected row reports itself partially loaded, a whole one doesn't", outcome.ProjectedIsPartial && !outcome.WholeIsPartial);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void RestoreOnlyTheLoadedColumnsOnUndo()
    {
        SQLiteDatabase db = SetupDb();
        When.A<SQLiteDatabase>("saves a renamed projected row, then undoes it, as DaoTransaction.Rollback does",
            db,
            database =>
            {
                TestItem projected = TestItem.TopProjected(1, c => c.Name == "alpha", null, database, "Name").Single();
                projected.Name = "renamed";
                projected.Save(database);
                projected.Undo(database);
                TestItem reloaded = TestItem.GetById(projected.Id!.Value, database)!;
                return new SaveOutcome(reloaded.Name ?? string.Empty, reloaded.Description, reloaded.Quantity, TestItem.LoadAll(database).Count);
            })
        .TheTest
        .ShouldPass<SaveOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the loaded column is restored ({outcome.Name})", outcome.Name == "alpha");
            because.ItsTrue($"the omitted columns keep their stored values ({outcome.Description}, {outcome.Quantity})", outcome.Description == "long text for alpha" && outcome.Quantity == 5);
            because.ItsTrue($"no row was added ({outcome.Rows})", outcome.Rows == 3);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseToUndeleteAProjectedRow()
    {
        SQLiteDatabase db = SetupDb();
        When.A<SQLiteDatabase>("deletes alpha through a projected read and tries to undelete it",
            db,
            database =>
            {
                TestItem projected = TestItem.TopProjected(1, c => c.Name == "alpha", null, database, "Name").Single();
                projected.Delete(database);
                bool refused = false;
                try
                {
                    projected.Undelete(database);
                }
                catch (InvalidOperationException)
                {
                    refused = true;
                }

                return new UndeleteOutcome(refused, TestItem.LoadAll(database).Count);
            })
        .TheTest
        .ShouldPass<UndeleteOutcome>((because, _, outcome) =>
        {
            because.ItsTrue("re-inserting a row read without some columns is refused, since it would store them empty", outcome.Refused);
            because.ItsTrue($"and nothing is re-inserted ({outcome.Rows})", outcome.Rows == 2);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseToDeleteAProjectedRowInsideATransaction()
    {
        SQLiteDatabase db = SetupDb();
        When.A<SQLiteDatabase>("renames bravo and tries to delete a projected alpha in a transaction, then rolls it back",
            db,
            database =>
            {
                ulong bravoId = TestItem.TopProjected(1, c => c.Name == "bravo", null, database, "Name").Single().Id!.Value;
                bool refused = false;
                IDatabase restored;
                IDaoTransaction tx = Db.BeginTransaction(database);
                try
                {
                    TestItem bravo = TestItem.GetById(bravoId, tx.Database)!;
                    bravo.Name = "bravo-renamed";
                    bravo.Save(tx.Database);

                    TestItem projected = TestItem.TopProjected(1, c => c.Name == "alpha", null, tx.Database, "Name").Single();
                    try
                    {
                        projected.Delete(tx.Database);
                    }
                    catch (InvalidOperationException)
                    {
                        refused = true;
                    }
                }
                finally
                {
                    tx.Dispose();
                }

                restored = Db.For(database.ConnectionName!);
                string[] names = TestItem.LoadAll(database).Select(i => i.Name ?? string.Empty).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                return new TransactionOutcome(refused, names, ReferenceEquals(restored, database));
            })
        .TheTest
        .ShouldPass<TransactionOutcome>((because, _, outcome) =>
        {
            because.ItsTrue("deleting a projected row inside a transaction is refused before it runs", outcome.Refused);
            because.ItsTrue($"the row survives and the full row's update is rolled back ({string.Join(",", outcome.Names)})", outcome.Names.SequenceEqual(new[] { "alpha", "bravo", "charlie" }));
            because.ItsTrue("and disposing the transaction restores the connection's database", outcome.DatabaseRestored);
        })
        .SoBeHappy(cleanup => CleanupDb(db))
        .UnlessItFailed();
    }

    [UnitTest]
    public void CapAProjectionOnEveryProvider()
    {
        When.A<MySqlSqlStringBuilder>("renders a projected Top on MySQL, MSSQL, Oracle and Firebird",
            new MySqlSqlStringBuilder(),
            mysql => new[]
            {
                mysql.SelectTop<TestItem>(3, "Name").ToString()!,
                new MsSqlSqlStringBuilder().SelectTop<TestItem>(3, "Name").ToString()!,
                new OracleSqlStringBuilder().SelectTop<TestItem>(3, "Name").ToString()!,
                new FirebirdSqlSqlStringBuilder().SelectTop<TestItem>(3, "Name").ToString()!,
            })
        .TheTest
        .ShouldPass<string[]>((because, _, sql) =>
        {
            because.ItsTrue($"MySQL ends with LIMIT ({sql[0]})", sql[0].TrimEnd().EndsWith("LIMIT 3", StringComparison.Ordinal));
            because.ItsTrue($"MSSQL renders TOP ({sql[1]})", sql[1].Contains("SELECT TOP 3 ", StringComparison.Ordinal));
            because.ItsTrue($"Oracle ends with FETCH FIRST ({sql[2]})", sql[2].TrimEnd().EndsWith("FETCH FIRST 3 ROWS ONLY", StringComparison.Ordinal));
            because.ItsTrue($"Firebird renders FIRST ({sql[3]})", sql[3].StartsWith("SELECT FIRST 3 ", StringComparison.Ordinal));
            because.ItsTrue("none reads a column it wasn't asked for", sql.All(s => !s.Contains("Description", StringComparison.Ordinal) && !s.Contains("Quantity", StringComparison.Ordinal)));
        })
        .SoBeHappy()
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

    private sealed record UuidOutcome(string AlphaBefore, string AlphaAfter, string? AlphaNotes, string BravoBefore, string BravoAfter, bool ProjectedIsPartial, bool WholeIsPartial);

    private sealed record UndeleteOutcome(bool Refused, int Rows);

    private sealed record TransactionOutcome(bool Refused, string[] Names, bool DatabaseRestored);

    private sealed record RenderOutcome(string Sqlite, string Postgres, string Everything, string Whole);
}
