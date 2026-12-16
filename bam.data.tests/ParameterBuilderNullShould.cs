using System.Data.Common;
using Bam.Data;
using Bam.Test;

namespace Bam.Tests;

/// <summary>
/// bam.data#84: the MySQL, Oracle, Firebird and SQL Server parameter builders bind a null value as SQL NULL
/// (<see cref="DBNull.Value"/>) from either overload, as bam.data#81 made the Npgsql builder do. ADO.NET providers read a
/// parameter whose <c>Value</c> is null as "not supplied", not as NULL.
/// </summary>
[UnitTestMenu("Parameter builders' null binding should")]
public class ParameterBuilderNullShould : UnitTestMenuContainer
{
    [UnitTest]
    public void BindNullAsDbNullOnMySql()
    {
        AssertNullBinding("MySQL", new MySqlParameterBuilder(), "@");
    }

    [UnitTest]
    public void BindNullAsDbNullOnOracle()
    {
        AssertNullBinding("Oracle", new OracleParameterBuilder(), ":");
    }

    [UnitTest]
    public void BindNullAsDbNullOnFirebird()
    {
        AssertNullBinding("Firebird", new FirebirdSqlParameterBuilder(), "@");
    }

    [UnitTest]
    public void BindNullAsDbNullOnSqlServer()
    {
        AssertNullBinding("SQL Server", new MsSqlParameterBuilder(), "@");
    }

    private static void AssertNullBinding(string provider, ParameterBuilder builder, string prefix)
    {
        When.A<ParameterBuilder>($"{provider} builds parameters for a null value by name and from parameter info, and for a set value",
            builder,
            b =>
            {
                DbParameter byName = b.BuildParameter("CreatedBy", null!);
                DbParameter byInfo = b.BuildParameter(new ParameterInfo { ColumnName = "CreatedBy", Number = 14, Value = null });
                DbParameter set = b.BuildParameter(new ParameterInfo { ColumnName = "CreatedBy", Number = 15, Value = "alice" });
                return new NullBindingOutcome(byName, byInfo, set);
            })
        .TheTest
        .ShouldPass<NullBindingOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"by name, null binds as DBNull.Value ({outcome.ByName.Value?.GetType().Name ?? "null"})", outcome.ByName.Value == DBNull.Value);
            because.ItsTrue($"with its prefixed name ({outcome.ByName.ParameterName})", outcome.ByName.ParameterName == prefix + "CreatedBy");
            because.ItsTrue($"from parameter info, null binds as DBNull.Value ({outcome.ByInfo.Value?.GetType().Name ?? "null"})", outcome.ByInfo.Value == DBNull.Value);
            because.ItsTrue($"with its numbered name ({outcome.ByInfo.ParameterName})", outcome.ByInfo.ParameterName == prefix + "CreatedBy14");
            because.ItsTrue("a set value is bound unchanged", "alice".Equals(outcome.Set.Value));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record NullBindingOutcome(DbParameter ByName, DbParameter ByInfo, DbParameter Set);
}
