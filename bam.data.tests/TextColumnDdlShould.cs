using Bam.Data;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Tests;

/// <summary>
/// bam.generators#44: each schema writer renders an unbounded <c>Text</c> column as its provider's unbounded text type,
/// and a <c>VarChar</c> at its declared length up to the provider's ceiling, beyond which it renders as unbounded text.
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

    [UnitTest]
    public void RenderAVarCharOverTheProvidersCeilingAsUnboundedText()
    {
        When.A<TextColumnDdlShould>("renders VarChar(16000), VarChar(20000) and each provider's largest VarChar",
            () => this,
            _ => new DdlOutcome(new[]
            {
                new MsSqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("16000")),
                new OracleSqlStringBuilder().GetColumnDefinition(VarCharColumn("16000")),
                new FirebirdSqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("16000")),
                new MySqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("20000")),
                new MsSqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("8000")),
                new OracleSqlStringBuilder().GetColumnDefinition(VarCharColumn("4000")),
                new FirebirdSqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("8191")),
                new MySqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("16383")),
                new NpgsqlSqlStringBuilder().GetColumnDefinition(VarCharColumn("10485761")),
            }))
        .TheTest
        .ShouldPass<DdlOutcome>((because, outcome) =>
        {
            string[] d = outcome.Definitions;
            because.ItsTrue($"SQL Server: over 8000 is NVARCHAR(MAX) ({d[0]})", d[0].Contains("NVARCHAR(MAX)"));
            because.ItsTrue($"Oracle: over 4000 is CLOB ({d[1]})", d[1].Contains(" CLOB"));
            because.ItsTrue($"Firebird: over 8191 is BLOB SUB_TYPE TEXT ({d[2]})", d[2].Contains("BLOB SUB_TYPE TEXT"));
            because.ItsTrue($"MySQL: over 16383 is LONGTEXT ({d[3]})", d[3].Contains("LONGTEXT"));
            because.ItsTrue($"SQL Server keeps VarChar(8000) ({d[4]})", d[4].Contains("VarChar(8000)"));
            because.ItsTrue($"Oracle keeps VARCHAR2(4000) ({d[5]})", d[5].Contains("VARCHAR2(4000)"));
            because.ItsTrue($"Firebird keeps VARCHAR(8191) ({d[6]})", d[6].Contains("(8191)") && !d[6].Contains("BLOB"));
            because.ItsTrue($"MySQL keeps VARCHAR(16383) ({d[7]})", d[7].Contains("(16383)") && !d[7].Contains("LONGTEXT"));
            because.ItsTrue($"PostgreSQL: over 10485760 is text ({d[8]})", d[8].Contains(" text") && !d[8].Contains("("));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MatchTheTextTypeInAnyCase()
    {
        When.A<TextColumnDdlShould>("renders TEXT, Text and text on Oracle",
            () => this,
            _ => new DdlOutcome(new[] { "TEXT", "Text", "text" }
                .Select(type => new OracleSqlStringBuilder().GetColumnDefinition(new ColumnAttribute { Name = "StackTrace", DbDataType = type, MaxLength = "", AllowNull = true }))
                .ToArray()))
        .TheTest
        .ShouldPass<DdlOutcome>((because, outcome) =>
            because.ItsTrue($"each is CLOB ({string.Join(" | ", outcome.Definitions)})", outcome.Definitions.All(ddl => ddl.Contains(" CLOB"))))
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static ColumnAttribute TextColumn() => new ColumnAttribute { Name = "StackTrace", DbDataType = "Text", MaxLength = "", AllowNull = true };

    private static ColumnAttribute VarCharColumn(string maxLength) => new ColumnAttribute { Name = "Summary", DbDataType = "VarChar", MaxLength = maxLength, AllowNull = true };

    private sealed record DdlOutcome(string[] Definitions);
}
