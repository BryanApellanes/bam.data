using System.Data;
using System.Data.Common;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// Covers bam.data#61: ensuring a schema adds the columns an existing table lacks, before the indexes that may name
/// them, and reports a column it couldn't add instead of tolerating it.
/// </summary>
[UnitTestMenu("Add missing columns should", "amc")]
public class AddMissingColumnsShould : UnitTestMenuContainer
{
    [UnitTest]
    public void WriteTheAddsAfterTheTablesAndBeforeTheIndexes()
    {
        When.A<SQLiteSqlStringBuilder>("writes the schema script for a table that exists with only Id and TenantId",
            () => new SQLiteSqlStringBuilder(),
            writer =>
            {
                writer.ExistingColumns = tableName => tableName == "IndexTestTable" ? new[] { "id", "TENANTID" } : null;
                writer.WriteSchemaScript(typeof(Bam.Tests.IndexTestTableDao));
                string script = writer.ToString();
                return new ScriptOutcome(script, writer.AddedColumns.Select(column => column.ColumnName).ToArray());
            })
            .TheTest
            .ShouldPass<ScriptOutcome>((because, outcome) =>
            {
                int createTable = outcome.Script.IndexOf("CREATE TABLE", StringComparison.Ordinal);
                int addCreatedAt = outcome.Script.IndexOf("ALTER TABLE [IndexTestTable] ADD \"CreatedAt\"", StringComparison.Ordinal);
                int addEmail = outcome.Script.IndexOf("ALTER TABLE [IndexTestTable] ADD \"Email\"", StringComparison.Ordinal);
                int firstIndex = outcome.Script.IndexOf("CREATE ", createTable + 1, StringComparison.Ordinal);
                because.ItsTrue($"the two missing columns are added, matched without case ({string.Join(",", outcome.Added)})", outcome.Added.SequenceEqual(new[] { "CreatedAt", "Email" }));
                because.ItsTrue("the adds come after the CREATE TABLE", createTable >= 0 && addCreatedAt > createTable && addEmail > createTable);
                because.ItsTrue("and before the first CREATE INDEX", firstIndex > addEmail);
                because.ItsFalse("the key column is never added", outcome.Script.Contains("ADD \"Id\"", StringComparison.Ordinal));
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void WriteNoAddsWithoutAnExistingTable()
    {
        When.A<SQLiteSqlStringBuilder>("writes the schema script when the table doesn't exist, and when nothing says",
            () => new SQLiteSqlStringBuilder(),
            writer =>
            {
                writer.ExistingColumns = _ => null;
                writer.WriteSchemaScript(typeof(Bam.Tests.IndexTestTableDao));
                SQLiteSqlStringBuilder unaware = new SQLiteSqlStringBuilder();
                unaware.WriteSchemaScript(typeof(Bam.Tests.IndexTestTableDao));
                return new NoAddsOutcome(writer.ToString().Contains("ALTER TABLE", StringComparison.Ordinal), unaware.ToString().Contains("ALTER TABLE", StringComparison.Ordinal));
            })
            .TheTest
            .ShouldPass<NoAddsOutcome>((because, outcome) =>
            {
                because.ItsFalse("a table about to be created gets no adds", outcome.NewTableAdds);
                because.ItsFalse("a writer that isn't told the existing columns adds none", outcome.UnawareAdds);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void AddTheColumnsAnExistingTableLacksAndIndexThem()
    {
        When.A<SQLiteDatabase>("creates IndexTestTable with only Id and TenantId, writes a row, then ensures the type's schema",
            NewDatabase,
            database =>
            {
                try
                {
                    database.ExecuteSql("CREATE TABLE IndexTestTable (Id INTEGER PRIMARY KEY, TenantId INTEGER)");
                    database.ExecuteSql("INSERT INTO IndexTestTable (TenantId) VALUES (7)");
                    EnsureSchemaStatus status = database.TryEnsureSchema(typeof(Bam.Tests.IndexTestTableDao), true, out Exception failure);
                    database.ExecuteSql("INSERT INTO IndexTestTable (TenantId, CreatedAt, Email) VALUES (8, '2026-12-04', 'a@example.com')");
                    DataTable rows = database.GetDataTableFromReader("SELECT TenantId FROM IndexTestTable ORDER BY TenantId", Array.Empty<DbParameter>());
                    return new EnsureOutcome(status, failure?.Message, string.Join(",", database.GetTableColumnNames("[IndexTestTable]") ?? Array.Empty<string>()),
                        rows.Rows.Count, Indexes(database, "IndexTestTable"));
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<EnsureOutcome>((because, outcome) =>
            {
                because.ItsTrue($"ensuring the schema succeeds ({outcome.Failure})", outcome.Status == EnsureSchemaStatus.Success && outcome.Failure is null);
                because.ItsTrue($"CreatedAt and Email were added ({outcome.Columns})", outcome.Columns == "Id,TenantId,CreatedAt,Email");
                because.ItsTrue($"the old row is kept and a row naming the new columns inserts ({outcome.Rows})", outcome.Rows == 2);
                because.ItsTrue($"all three indexes exist, two of them over the new columns ({outcome.Indexes})", outcome.Indexes == 3);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void ReportAColumnItCouldNotAdd()
    {
        When.A<SQLiteDatabase>("creates NotNullAddTable with a row but without its NOT NULL column, then ensures the type's schema",
            NewDatabase,
            database =>
            {
                try
                {
                    database.ExecuteSql("CREATE TABLE NotNullAddTable (Id INTEGER PRIMARY KEY)");
                    // SQLite refuses a NOT NULL column with no default only when the table has rows, as an existing volume's does.
                    database.ExecuteSql("INSERT INTO NotNullAddTable (Id) VALUES (1)");
                    EnsureSchemaStatus status = database.TryEnsureSchema(typeof(NotNullAddTableDao), true, out Exception failure);
                    ColumnsNotAddedException? notAdded = failure as ColumnsNotAddedException;
                    return new RefusedOutcome(status, notAdded?.Missing.Select(column => $"{column.TableName}.{column.ColumnName}").ToArray() ?? Array.Empty<string>(), failure?.Message);
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<RefusedOutcome>((because, outcome) =>
            {
                because.ItsTrue($"ensuring the schema reports an error ({outcome.Status})", outcome.Status == EnsureSchemaStatus.Error);
                because.ItsTrue($"naming the column it couldn't add ({outcome.Message})", outcome.Missing.SequenceEqual(new[] { "NotNullAddTable.Required" }));
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void AnswerNullForATableThatDoesNotExist()
    {
        When.A<SQLiteDatabase>("asks for the columns of a table that doesn't exist",
            NewDatabase,
            database =>
            {
                int reported = 0;
                database.CommandException += (_, _) => reported++;
                try
                {
                    return new ProbeOutcome(database.GetTableColumnNames("[NoSuchTable]") is null, reported);
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<ProbeOutcome>((because, outcome) =>
            {
                because.ItsTrue("the answer is null", outcome.IsNull);
                because.ItsTrue($"and nothing is reported, since a missing table is expected ({outcome.Reported})", outcome.Reported == 0);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    private static int Indexes(SQLiteDatabase database, string tableName)
    {
        DbParameter tableNameParameter = database.ServiceProvider.Get<IParameterBuilder>().BuildParameter("@tableName", tableName);
        DataTable table = database.GetDataTableFromReader("SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = @tableName AND sql IS NOT NULL", new[] { tableNameParameter });
        return table.Rows.Count;
    }

    private static SQLiteDatabase NewDatabase()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        return new SQLiteDatabase(directory, "BamDataAddColumns");
    }

    private static void Cleanup(SQLiteDatabase database)
    {
        try
        {
            string directory = Path.GetDirectoryName(database.DatabaseFile?.FullName) ?? string.Empty;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort: SQLite may still hold the file briefly
        }
    }

    private sealed record ScriptOutcome(string Script, string[] Added);

    private sealed record NoAddsOutcome(bool NewTableAdds, bool UnawareAdds);

    private sealed record EnsureOutcome(EnsureSchemaStatus Status, string? Failure, string Columns, int Rows, int Indexes);

    private sealed record RefusedOutcome(EnsureSchemaStatus Status, string[] Missing, string? Message);

    private sealed record ProbeOutcome(bool IsNull, int Reported);
}

/// <summary>A hand-written Dao with a NOT NULL column that has no default, which can't be added to an existing table.</summary>
[Table("NotNullAddTable", "NotNullAdd")]
public class NotNullAddTableDao : Bam.Data.Dao
{
    public NotNullAddTableDao() : base()
    {
        this.SetKeyColumnName();
    }

    public NotNullAddTableDao(IDatabase db) : base(db)
    {
        this.SetKeyColumnName();
    }

    [KeyColumn(Name = "Id", DbDataType = "BigInt", MaxLength = "19")]
    public ulong? Id
    {
        get => GetULongValue("Id");
        set => SetValue("Id", value!);
    }

    [Column(Name = "Required", DbDataType = "VarChar", MaxLength = "64", AllowNull = false)]
    public string? Required
    {
        get => GetStringValue("Required");
        set => SetValue("Required", value!);
    }

    public override IQueryFilter GetUniqueFilter()
    {
        QueryFilter filter = new QueryFilter("Required") == (Required ?? string.Empty);
        return filter;
    }
}
