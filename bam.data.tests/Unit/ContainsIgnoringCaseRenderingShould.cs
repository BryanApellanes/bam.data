using Bam.Data.FirebirdSql;
using Bam.Data.MsSql;
using Bam.Data.MySql;
using Bam.Data.Npgsql;
using Bam.Data.Oracle;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#100: the untyped <see cref="QueryFilter.ContainsIgnoringCase"/> binds the escaped value and renders
/// <c>LOWER(column) LIKE LOWER(parameter) ESCAPE '!'</c> under each provider's own column quoting and parameter prefix.
/// </summary>
[UnitTestMenu("ContainsIgnoringCase rendering should", "cicr")]
public class ContainsIgnoringCaseRenderingShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RenderTheSameShapeUnderEveryProvider()
    {
        When.A<List<Dialect>>("renders ContainsIgnoringCase(\"50%_!\") on Description under each provider",
            () => new List<Dialect>
            {
                new Dialect("SQLite", new SQLiteDatabase(Path.GetTempPath(), "cicr-" + Guid.NewGuid().ToString("N")), "[Description]", "@"),
                new Dialect("MS SQL", new MsSqlDatabase(), "[Description]", "@"),
                new Dialect("Postgres", new NpgsqlDatabase(), "\"Description\"", ":"),
                new Dialect("MySQL", new MySqlDatabase(), "Description", "@"),
                new Dialect("Oracle", new OracleDatabase(), "Description", ":"),
                new Dialect("Firebird", new FirebirdSqlDatabase(), "\"Description\"", "@"),
            },
            (dialects) => dialects.Select(Render).ToList())
        .TheTest
        .ShouldPass<List<Rendered>>((because, renders) =>
        {
            foreach (Rendered rendered in renders)
            {
                because.ItsTrue($"{rendered.Provider} binds the escaped value ({rendered.Value})", rendered.Value == "%50!%!_!!%");
                because.ItsTrue($"{rendered.Provider} renders {rendered.Expected} ({rendered.Sql})", rendered.Sql.Contains(rendered.Expected, StringComparison.Ordinal));
                because.ItsTrue($"{rendered.Provider} binds the parameter it names ({rendered.ParameterName})", rendered.Sql.Contains("LOWER(" + rendered.ParameterName + ")", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static Rendered Render(Dialect dialect)
    {
        ISqlStringBuilder sql = dialect.Database.GetSqlStringBuilder();
        sql.Where(new QueryFilter("Description").ContainsIgnoringCase("50%_!"));
        Comparison bound = sql.Parameters.OfType<Comparison>().Single();
        string parameter = bound.ParameterPrefix + bound.ColumnName + bound.Number;
        string expected = $"LOWER({dialect.QuotedColumn}) LIKE LOWER({dialect.Prefix}Description";
        return new Rendered(dialect.Provider, sql.ToString() ?? string.Empty, bound.Value?.ToString() ?? string.Empty, parameter, expected + bound.Number + ") ESCAPE '!'");
    }

    private sealed record Dialect(string Provider, IDatabase Database, string QuotedColumn, string Prefix);

    private sealed record Rendered(string Provider, string Sql, string Value, string ParameterName, string Expected);
}
