using System.Data;
using System.Data.Common;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// Covers <see cref="Database.ExecuteSchemaScript(ISqlStringBuilder, IParameterBuilder)"/> running each statement as its
/// own command (bam.data#35): on SQLite the whole script used to run as one command, which stopped at the first table
/// that already existed, so a type or an index added to an existing schema was never created.
/// </summary>
[UnitTestMenu("Schema script should", "schscr")]
public class SchemaScriptShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RunTheStatementsAfterOneThatFails()
    {
        When.A<SQLiteDatabase>("creates table A, then runs a schema script that creates A and then B",
            NewDatabase,
            database =>
            {
                int reported = 0;
                database.CommandException += (_, _) => reported++;
                try
                {
                    database.ExecuteSql("CREATE TABLE A (Id INTEGER)");
                    SqlStringBuilder script = new SqlStringBuilder("CREATE TABLE A (Id INTEGER);\r\nCREATE TABLE B (Id INTEGER)");
                    script.Go();
                    database.ExecuteSchemaScript(script);
                    return new FailedFirstOutcome(Tables(database), reported);
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<FailedFirstOutcome>((because, outcome) =>
            {
                because.ItsTrue($"B was created though A's statement failed first ({outcome.Tables})", outcome.Tables == "A,B");
                because.ItsTrue($"the failing statement was reported once ({outcome.Reported})", outcome.Reported == 1);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void CreateAnIndexOnATableThatAlreadyExists()
    {
        When.A<SQLiteDatabase>("creates IndexTestTable by hand with no indexes, then ensures the schema of the type that declares them",
            NewDatabase,
            database =>
            {
                try
                {
                    database.ExecuteSql("CREATE TABLE IndexTestTable (Id INTEGER PRIMARY KEY, Uuid TEXT, Cuid TEXT, TenantId INTEGER, CreatedAt TEXT, Email TEXT)");
                    int before = Indexes(database, "IndexTestTable");
                    EnsureSchemaStatus status = database.TryEnsureSchema(typeof(Bam.Tests.IndexTestTableDao), true, out Exception failure);
                    return new IndexOutcome(before, Indexes(database, "IndexTestTable"), status, failure?.Message);
                }
                finally
                {
                    Cleanup(database);
                }
            })
            .TheTest
            .ShouldPass<IndexOutcome>((because, outcome) =>
            {
                because.ItsTrue($"ensuring the schema succeeds ({outcome.Failure})", outcome.Status == EnsureSchemaStatus.Success && outcome.Failure is null);
                because.ItsTrue("the table started with no declared indexes", outcome.Before == 0);
                because.ItsTrue($"all three declared indexes were created on the existing table ({outcome.After})", outcome.After == 3);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void SplitOnlyOutsideQuotesAndComments()
    {
        When.A<SchemaScriptShould>("splits a script whose literals, quoted names and comments contain the separator",
            () => this,
            _ =>
            {
                const string Go = ";\r\n";
                string script = "CREATE TABLE T (Name TEXT DEFAULT 'a;\r\nb', \"x;\r\ny\" INTEGER, [p;\r\nq] INTEGER)" + Go
                    + "-- a comment;\r\n" + "/* block;\r\n */ CREATE TABLE U (Note TEXT DEFAULT 'it''s;\r\nok')" + Go
                    + "   " + Go + "\r\n-- only a comment\r\n" + Go + "/* only a block comment */" + Go + "CREATE TABLE V (Id INTEGER)";
                IReadOnlyList<string> statements = SchemaScriptStatements.Split(script, Go);
                return new SplitOutcome(statements.Count, statements.Count > 0 ? statements[0] : string.Empty,
                    statements.Count > 1 ? statements[1] : string.Empty, statements.Count > 2 ? statements[2] : string.Empty,
                    SchemaScriptStatements.Split(string.Empty, Go).Count, SchemaScriptStatements.Split("A\r\nB", "\r\n").Count);
            })
            .TheTest
            .ShouldPass<SplitOutcome>((because, outcome) =>
            {
                because.ItsTrue($"three statements, the blank and comment-only ones left out ({outcome.Count})", outcome.Count == 3);
                because.ItsTrue("the first keeps its literal, quoted name and bracketed name whole", outcome.First.EndsWith("[p;\r\nq] INTEGER)", StringComparison.Ordinal) && outcome.First.Contains("'a;\r\nb'", StringComparison.Ordinal));
                because.ItsTrue("the second keeps its comments and its escaped quote", outcome.Second.StartsWith("-- a comment;", StringComparison.Ordinal) && outcome.Second.EndsWith("'it''s;\r\nok')", StringComparison.Ordinal));
                because.ItsTrue("the third is the last statement, with no trailing separator", outcome.Third == "CREATE TABLE V (Id INTEGER)");
                because.ItsTrue("an empty script has no statements", outcome.EmptyCount == 0);
                because.ItsTrue("a bare line-feed separator (Oracle's) splits lines", outcome.LineSplitCount == 2);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    private static string Tables(SQLiteDatabase database)
    {
        DataTable table = database.GetDataTableFromReader("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name", Array.Empty<DbParameter>());
        return string.Join(",", table.Rows.Cast<DataRow>().Select(row => row[0]?.ToString()));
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
        return new SQLiteDatabase(directory, "BamDataSchemaScript");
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

    private sealed record FailedFirstOutcome(string Tables, int Reported);

    private sealed record IndexOutcome(int Before, int After, EnsureSchemaStatus Status, string? Failure);

    private sealed record SplitOutcome(int Count, string First, string Second, string Third, int EmptyCount, int LineSplitCount);
}
