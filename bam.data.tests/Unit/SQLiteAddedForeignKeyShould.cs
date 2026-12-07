using System.Data;
using System.Data.Common;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// Covers bam.data#63: on SQLite, a foreign key column added to an existing table carries its reference, as the same
/// column would in a CREATE TABLE.
/// </summary>
[UnitTestMenu("SQLite added foreign key should", "safk")]
public class SQLiteAddedForeignKeyShould : UnitTestMenuContainer
{
    [UnitTest]
    public void WriteTheReferenceInlineWhenAddingAForeignKeyColumn()
    {
        When.A<SQLiteSqlStringBuilder>("writes the schema script for FkChildTable existing with only Id",
            () => new SQLiteSqlStringBuilder(),
            writer =>
            {
                writer.ExistingColumns = tableName => tableName == "FkChildTable" ? new[] { "Id" } : null;
                writer.WriteSchemaScript(typeof(FkChildTableDao));
                SQLiteSqlStringBuilder plain = new SQLiteSqlStringBuilder();
                plain.WriteAddColumn("FkChildTable", new ColumnAttribute { Name = "Note", DbDataType = "VarChar", MaxLength = "64", AllowNull = true });
                return new AddScriptOutcome(writer.ToString(), plain.ToString());
            })
            .TheTest
            .ShouldPass<AddScriptOutcome>((because, outcome) =>
            {
                because.ItsTrue($"the added ParentId references FkParentTable(Id) ({outcome.Script})",
                    outcome.Script.Contains("ALTER TABLE [FkChildTable] ADD \"ParentId\" BigInt REFERENCES [FkParentTable](Id)", StringComparison.Ordinal));
                because.ItsFalse($"a plain column gets no reference ({outcome.PlainAdd})", outcome.PlainAdd.Contains("REFERENCES", StringComparison.Ordinal));
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void DeclareTheReferenceOfAForeignKeyColumnAddedToATableWithRows()
    {
        When.A<SQLiteDatabase>("creates FkParentTable and FkChildTable without ParentId, writes a row, ensures the schema, then inserts an orphan with foreign keys on",
            NewDatabase,
            database =>
            {
                try
                {
                    database.ExecuteSql("CREATE TABLE FkParentTable (Id INTEGER PRIMARY KEY)");
                    database.ExecuteSql("CREATE TABLE FkChildTable (Id INTEGER PRIMARY KEY)");
                    database.ExecuteSql("INSERT INTO FkParentTable (Id) VALUES (1)");
                    database.ExecuteSql("INSERT INTO FkChildTable (Id) VALUES (1)");
                    EnsureSchemaStatus status = database.TryEnsureSchema(typeof(FkChildTableDao), true, out Exception failure);
                    DataTable references = database.GetDataTableFromReader("PRAGMA foreign_key_list(FkChildTable)", Array.Empty<DbParameter>());
                    string reference = references.Rows.Count == 1
                        ? $"{references.Rows[0]["from"]}->{references.Rows[0]["table"]}.{references.Rows[0]["to"]}"
                        : $"{references.Rows.Count} references";
                    string orphan = Outcome(() => database.ExecuteSql("PRAGMA foreign_keys = ON; INSERT INTO FkChildTable (Id, ParentId) VALUES (2, 99)"));
                    string matched = Outcome(() => database.ExecuteSql("PRAGMA foreign_keys = ON; INSERT INTO FkChildTable (Id, ParentId) VALUES (3, 1)"));
                    return new EnsureReferenceOutcome(status, failure?.Message, reference, orphan, matched);
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<EnsureReferenceOutcome>((because, outcome) =>
            {
                because.ItsTrue($"ensuring the schema succeeds ({outcome.Failure})", outcome.Status == EnsureSchemaStatus.Success && outcome.Failure is null);
                because.ItsTrue($"the added ParentId references FkParentTable.Id ({outcome.Reference})", outcome.Reference == "ParentId->FkParentTable.Id");
                because.ItsTrue($"with foreign keys on, an orphan ParentId is refused ({outcome.Orphan})", outcome.Orphan.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase));
                because.ItsTrue($"a ParentId that matches a parent inserts ({outcome.Matched})", outcome.Matched == "inserted");
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    private static string Outcome(Action insert)
    {
        try
        {
            insert();
            return "inserted";
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static SQLiteDatabase NewDatabase()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        return new SQLiteDatabase(directory, "BamDataAddedForeignKey");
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

    private sealed record AddScriptOutcome(string Script, string PlainAdd);

    private sealed record EnsureReferenceOutcome(EnsureSchemaStatus Status, string? Failure, string Reference, string Orphan, string Matched);
}

/// <summary>A hand-written parent Dao for <see cref="SQLiteAddedForeignKeyShould"/>.</summary>
[Table("FkParentTable", "FkAdd")]
public class FkParentTableDao : Bam.Data.Dao
{
    public FkParentTableDao() : base()
    {
        this.SetKeyColumnName();
    }

    public FkParentTableDao(IDatabase db) : base(db)
    {
        this.SetKeyColumnName();
    }

    [KeyColumn(Name = "Id", DbDataType = "BigInt", MaxLength = "19")]
    public ulong? Id
    {
        get => GetULongValue("Id");
        set => SetValue("Id", value!);
    }

    public override IQueryFilter GetUniqueFilter()
    {
        QueryFilter filter = new QueryFilter("Id") == (Id ?? 0UL);
        return filter;
    }
}

/// <summary>A hand-written child Dao whose ParentId references <see cref="FkParentTableDao"/>.</summary>
[Table("FkChildTable", "FkAdd")]
public class FkChildTableDao : Bam.Data.Dao
{
    public FkChildTableDao() : base()
    {
        this.SetKeyColumnName();
    }

    public FkChildTableDao(IDatabase db) : base(db)
    {
        this.SetKeyColumnName();
    }

    [KeyColumn(Name = "Id", DbDataType = "BigInt", MaxLength = "19")]
    public ulong? Id
    {
        get => GetULongValue("Id");
        set => SetValue("Id", value!);
    }

    [ForeignKey(Table = "FkChildTable", Name = "ParentId", DbDataType = "BigInt", MaxLength = "", AllowNull = true, ReferencedKey = "Id", ReferencedTable = "FkParentTable")]
    public ulong? ParentId
    {
        get => GetULongValue("ParentId");
        set => SetValue("ParentId", value!);
    }

    public override IQueryFilter GetUniqueFilter()
    {
        QueryFilter filter = new QueryFilter("Id") == (Id ?? 0UL);
        return filter;
    }
}
