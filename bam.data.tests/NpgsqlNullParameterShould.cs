using Bam.Data;
using Bam.Test;
using Npgsql;

namespace Bam.Tests;

/// <summary>
/// bam.data#81: a null value binds as SQL NULL (<see cref="DBNull.Value"/>) on Postgres. Npgsql refuses a parameter whose
/// <c>Value</c> is null and that has no type, so saving a DAO with an unset nullable column failed there, while SQLite
/// accepted it.
/// </summary>
[UnitTestMenu("Npgsql null parameters should")]
public class NpgsqlNullParameterShould : UnitTestMenuContainer
{
    [UnitTest]
    public void BindANullValueAsDbNullFromEitherOverload()
    {
        When.A<NpgsqlParameterBuilder>("builds parameters for a null value by name and from a column's parameter info, and for a set value",
            new NpgsqlParameterBuilder(),
            builder =>
            {
                NpgsqlParameter byName = (NpgsqlParameter)builder.BuildParameter("CreatedBy", null!);
                NpgsqlParameter byInfo = (NpgsqlParameter)builder.BuildParameter(new ParameterInfo { ColumnName = "CreatedBy", Number = 14, Value = null });
                NpgsqlParameter set = (NpgsqlParameter)builder.BuildParameter(new ParameterInfo { ColumnName = "CreatedBy", Number = 15, Value = "alice" });
                return new NullBindingOutcome(byName, byInfo, set);
            })
        .TheTest
        .ShouldPass<NullBindingOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"by name, null binds as DBNull.Value ({outcome.ByName.Value?.GetType().Name ?? "null"})", outcome.ByName.Value == DBNull.Value);
            because.ItsTrue("with its prefixed name", outcome.ByName.ParameterName == ":CreatedBy");
            because.ItsTrue($"from parameter info, null binds as DBNull.Value ({outcome.ByInfo.Value?.GetType().Name ?? "null"})", outcome.ByInfo.Value == DBNull.Value);
            because.ItsTrue("with its numbered name", outcome.ByInfo.ParameterName == ":CreatedBy14");
            because.ItsTrue("a set value is bound unchanged", "alice".Equals(outcome.Set.Value));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record NullBindingOutcome(NpgsqlParameter ByName, NpgsqlParameter ByInfo, NpgsqlParameter Set);
}
