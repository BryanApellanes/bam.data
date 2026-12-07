using Bam.Data;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Tests;

[UnitTestMenu("Postgres column types should")]
public class PostgresColumnTypeShould : UnitTestMenuContainer
{
    public PostgresColumnTypeShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
    {
    }

    [UnitTest]
    public void RenderBigIntColumnsAsBigInt()
    {
        When.A<NpgsqlSqlStringBuilder>("renders BigInt and Int columns at their own widths",
            new NpgsqlSqlStringBuilder(),
            (builder) => new ColumnTypeOutcome(
                builder.GetColumnDefinition(new ColumnAttribute { Name = "Count", DbDataType = "BigInt", MaxLength = "19", AllowNull = true }),
                builder.GetColumnDefinition(new ColumnAttribute { Name = "Small", DbDataType = "Int", MaxLength = "10", AllowNull = false })))
        .TheTest
        .ShouldPass<ColumnTypeOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a BigInt column is BIGINT with no length ({outcome.BigInt})", outcome.BigInt.EndsWith(" BIGINT"));
            because.ItsTrue($"an Int column stays INT ({outcome.Int})", outcome.Int.EndsWith(" INT NOT NULL"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RenderBigIntKeysAsBigSerial()
    {
        When.A<NpgsqlSqlStringBuilder>("renders a BigInt key as BIGSERIAL and an Int key as SERIAL",
            new NpgsqlSqlStringBuilder(),
            (builder) => new ColumnTypeOutcome(
                builder.GetKeyColumnDefinition(new KeyColumnAttribute { Name = "Id", DbDataType = "BigInt", MaxLength = "19" }),
                builder.GetKeyColumnDefinition(new KeyColumnAttribute { Name = "Id", DbDataType = "Int", MaxLength = "10" })))
        .TheTest
        .ShouldPass<ColumnTypeOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a BigInt key is bigserial ({outcome.BigInt})", outcome.BigInt.Contains(" bigserial") && outcome.BigInt.Contains("PRIMARY KEY"));
            because.ItsTrue($"an Int key stays serial ({outcome.Int})", outcome.Int.Contains(" serial") && !outcome.Int.Contains("bigserial"));
            because.ItsTrue("neither key carries a length", !outcome.BigInt.Contains("(") && !outcome.Int.Contains("("));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CreateTestItemWithBigSerialKey()
    {
        When.A<NpgsqlSqlStringBuilder>("writes TestItem's CREATE TABLE with a 64-bit key",
            new NpgsqlSqlStringBuilder(),
            (builder) =>
            {
                builder.WriteSchemaScript<Bam.Data.Tests.Dao.TestItem>();
                string script = builder.ToString();
                int start = script.IndexOf("CREATE TABLE TestItem (", StringComparison.Ordinal);
                if (start < 0)
                {
                    return string.Empty;
                }
                int end = script.IndexOf(";", start, StringComparison.Ordinal);
                return end < 0 ? script.Substring(start) : script.Substring(start, end - start);
            })
        .TheTest
        .ShouldPass<string>((because, _, sql) =>
        {
            because.ItsTrue("the script creates TestItem", sql.Length > 0);
            because.ItsTrue($"the Id key is bigserial ({sql})", sql.Contains("\"Id\" bigserial") && sql.Contains("PRIMARY KEY"));
            because.ItsTrue("no 32-bit serial key is written", !sql.Contains(" serial"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record ColumnTypeOutcome(string BigInt, string Int);
}
