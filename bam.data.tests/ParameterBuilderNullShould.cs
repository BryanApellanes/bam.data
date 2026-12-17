using System.Data.Common;
using Bam.Data;
using Bam.Test;

namespace Bam.Tests;

/// <summary>
/// bam.data#84: the MySQL, Oracle, Firebird and SQL Server parameter builders bind a null value as SQL NULL from either
/// overload, explicitly, as the Npgsql builder does since bam.data#81. Npgsql refuses a raw null; these clients accept one:
/// MySql.Data sends NULL for it (checked against a live mysql:8.0 in the #95 review), FbParameter turns it into
/// DBNull.Value itself, and OracleParameter ends up in the same state for null and DBNull.Value. So this is a consistency
/// change with no behaviour change, and the tests pin the explicit binding.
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
    public void BindNullAsSqlNullOnOracle()
    {
        // ODP.NET normalizes the stored value: OracleParameter.Value reads DBNull.Value back as null, so ODP.NET
        // binds a null and DBNull.Value alike. So the builder's DBNull.Value can't be observed here; the assertion accepts either form.
        AssertNullBinding("Oracle", new OracleParameterBuilder(), ":", value => value == null || value == DBNull.Value);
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

    private static void AssertNullBinding(string provider, ParameterBuilder builder, string prefix, Func<object?, bool>? isSqlNull = null)
    {
        Func<object?, bool> bindsAsNull = isSqlNull ?? (value => value == DBNull.Value);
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
            because.ItsTrue($"by name, null binds as SQL NULL ({outcome.ByName.Value?.GetType().Name ?? "null"})", bindsAsNull(outcome.ByName.Value));
            because.ItsTrue($"with its prefixed name ({outcome.ByName.ParameterName})", outcome.ByName.ParameterName == prefix + "CreatedBy");
            because.ItsTrue($"from parameter info, null binds as SQL NULL ({outcome.ByInfo.Value?.GetType().Name ?? "null"})", bindsAsNull(outcome.ByInfo.Value));
            because.ItsTrue($"with its numbered name ({outcome.ByInfo.ParameterName})", outcome.ByInfo.ParameterName == prefix + "CreatedBy14");
            because.ItsTrue("a set value is bound unchanged", "alice".Equals(outcome.Set.Value));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record NullBindingOutcome(DbParameter ByName, DbParameter ByInfo, DbParameter Set);
}
