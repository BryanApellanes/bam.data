using Bam.Data.FirebirdSql;
using Bam.Data.MsSql;
using Bam.Data.MySql;
using Bam.Data.Npgsql;
using Bam.Data.Oracle;
using Bam.Data.SQLite;
using Bam.Data.Tests.Dao;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#101: a row-limited query with several sort columns renders every column, in order, each with its own
/// direction, under every provider, and the row limit still applies to the whole ordering.  Oracle's row cap is
/// excluded until bam.data#104.
/// </summary>
[UnitTestMenu("OrderBy rendering should", "obr")]
public class OrderByRenderingShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RenderEveryColumnInARowLimitedQueryUnderEveryProvider()
    {
        When.A<List<Dialect>>("renders Top(3) ordered by Quantity desc, Price desc, Id asc under each provider",
            () => new List<Dialect>
            {
                new Dialect("SQLite", new SQLiteDatabase(Path.GetTempPath(), "obr-" + Guid.NewGuid().ToString("N")), "[{0}]"),
                new Dialect("MS SQL", new MsSqlDatabase(), "[{0}]"),
                new Dialect("Postgres", new NpgsqlDatabase(), "\"{0}\""),
                new Dialect("MySQL", new MySqlDatabase(), "{0}"),
                new Dialect("Oracle", new OracleDatabase(), "{0}"),
                new Dialect("Firebird", new FirebirdSqlDatabase(), "\"{0}\""),
            },
            (dialects) => dialects.Select(Render).ToList())
        .TheTest
        .ShouldPass<List<Rendered>>((because, renders) =>
        {
            foreach (Rendered rendered in renders)
            {
                because.ItsTrue($"{rendered.Provider} orders by all three columns ({rendered.Sql})", rendered.Sql.Contains(rendered.ExpectedOrder, StringComparison.Ordinal));
                if (rendered.Provider != "Oracle")
                {
                    // Oracle's row cap is appended after ORDER BY as "AND ROWNUM <= n", which is invalid: bam.data#104.
                    because.ItsTrue($"{rendered.Provider} caps the rows ({rendered.Sql})", rendered.CapsRows);
                }
                because.ItsTrue($"{rendered.Provider} keeps a single-column order unchanged ({rendered.SingleColumnSql})", rendered.SingleColumnSql.Contains(rendered.ExpectedSingle, StringComparison.Ordinal) && !rendered.SingleColumnSql.Contains(rendered.ExpectedSingle + ",", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static Rendered Render(Dialect dialect)
    {
        OrderBy<TestItemColumns> order = Order.By<TestItemColumns>(c => c.Quantity, SortOrder.Descending)
            .ThenBy(c => c.Price, SortOrder.Descending)
            .ThenBy(c => c.Id, SortOrder.Ascending);
        string sql = Build(dialect.Database, order);
        string single = Build(dialect.Database, Order.By<TestItemColumns>(c => c.Quantity, SortOrder.Descending));
        string q = string.Format(dialect.Quote, "Quantity");
        string expectedOrder = $"ORDER BY {q} DESC, {string.Format(dialect.Quote, "Price")} DESC, {string.Format(dialect.Quote, "Id")} ASC";
        string upper = sql.ToUpperInvariant();
        bool caps = upper.Contains("TOP 3") || upper.Contains("LIMIT 3") || upper.Contains("FETCH FIRST 3") || upper.Contains("FIRST 3") || upper.Contains("ROWS 3");
        return new Rendered(dialect.Provider, sql, expectedOrder, caps, single, $"ORDER BY {q} DESC");
    }

    private static string Build(IDatabase database, OrderBy<TestItemColumns> order)
    {
        IQuerySet query = database.GetQuerySet();
        query.Top<TestItem>(3);
        query.Where(new TestItemColumns().Description == "tie");
        query.OrderBy<TestItemColumns>(order);
        query.Go();
        return query.ToString() ?? string.Empty;
    }

    private sealed record Dialect(string Provider, IDatabase Database, string Quote);

    private sealed record Rendered(string Provider, string Sql, string ExpectedOrder, bool CapsRows, string SingleColumnSql, string ExpectedSingle);
}
