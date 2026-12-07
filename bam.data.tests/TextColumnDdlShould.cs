using Bam.Data;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Tests;

/// <summary>
/// bam.generators#44: each schema writer renders an unbounded <c>Text</c> column as its provider's unbounded text type,
/// and a <c>VarChar</c> with any length as before.
/// </summary>
[UnitTestMenu("Text column DDL should")]
public class TextColumnDdlShould : UnitTestMenuContainer
{
    public TextColumnDdlShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
    {
    }

    [UnitTest]
    public void RenderTextAsEachProvidersUnboundedType()
    {
        When.A<TextColumnDdlShould>("renders a Text column on all six schema writers",
            () => this,
            _ => new DdlOutcome(new[]
            {
                new NpgsqlSqlStringBuilder().GetColumnDefinition(TextColumn()),
                new MsSqlSqlStringBuilder().GetColumnDefinition(TextColumn()),
                new MySqlSqlStringBuilder().GetColumnDefinition(TextColumn()),
                new SQLiteSqlStringBuilder().GetColumnDefinition(TextColumn()),
                new OracleSqlStringBuilder().GetColumnDefinition(TextColumn()),
                new FirebirdSqlSqlStringBuilder().GetColumnDefinition(TextColumn()),
            }))
        .TheTest
        .ShouldPass<DdlOutcome>((because, outcome) =>
        {
            string[] expected = { " text", " NVARCHAR(MAX)", " LONGTEXT", " TEXT", " CLOB", " BLOB SUB_TYPE TEXT" };
            string[] providers = { "PostgreSQL", "SQL Server", "MySQL", "SQLite", "Oracle", "Firebird" };
            for (int index = 0; index < expected.Length; index++)
            {
                string ddl = outcome.Definitions[index];
                because.ItsTrue($"{providers[index]} renders{expected[index]} ({ddl})", ddl.Contains("StackTrace") && ddl.Contains(expected[index]));
                because.ItsTrue($"{providers[index]} gives it no length ({ddl})", !ddl.Contains("()") && !ddl.Contains("(4000)"));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepRenderingVarCharAtItsLength()
    {
        When.A<TextColumnDdlShould>("renders VarChar(16000) and the default VarChar(4000)",
            () => this,
            _ => new DdlOutcome(new[]
            {
                new NpgsqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("16000")),
                new NpgsqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("4000")),
                new MySqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("16000")),
            }))
        .TheTest
        .ShouldPass<DdlOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a declared length is kept ({outcome.Definitions[0]})", outcome.Definitions[0].Contains("varchar(16000)"));
            because.ItsTrue($"the default stays 4000 ({outcome.Definitions[1]})", outcome.Definitions[1].Contains("varchar(4000)"));
            because.ItsTrue($"and on MySQL ({outcome.Definitions[2]})", outcome.Definitions[2].Contains("(16000)"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static ColumnAttribute TextColumn() => new ColumnAttribute { Name = "StackTrace", DbDataType = "Text", MaxLength = "", AllowNull = true };

    private static ColumnAttribute VarCharColumn(string maxLength) => new ColumnAttribute { Name = "Summary", DbDataType = "VarChar", MaxLength = maxLength, AllowNull = true };

    private sealed record DdlOutcome(string[] Definitions);
}
