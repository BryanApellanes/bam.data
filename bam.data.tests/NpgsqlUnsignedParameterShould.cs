using Bam.Data;
using Bam.Data.Tests.Dao;
using Bam.Test;
using Npgsql;

namespace Bam.Tests;

/// <summary>
/// bam.data#91: Postgres binds an unsigned value as <c>bigint</c> when it fits, the type of key, foreign-key and mapped
/// ulong columns, so a comparison can use the column's index. A ulong above <see cref="long.MaxValue"/> stays
/// <c>numeric</c>, which no <c>bigint</c> column can hold anyway.
/// </summary>
[UnitTestMenu("Npgsql unsigned parameters should", Selector = "npgu")]
public class NpgsqlUnsignedParameterShould : UnitTestMenuContainer
{
    private const ulong AboveLong = (ulong)long.MaxValue + 1;

    [UnitTest]
    public void BindAnUnsignedValueThatFitsAsBigint()
    {
        When.A<NpgsqlParameterBuilder>("binds ulongs at and around long.MaxValue, a uint and a long, from parameter info and by name",
            new NpgsqlParameterBuilder(),
            builder => new UnsignedOutcome(
                Bound(builder, 42UL),
                Bound(builder, (ulong)long.MaxValue),
                Bound(builder, AboveLong),
                Bound(builder, ulong.MaxValue),
                Bound(builder, uint.MaxValue),
                Bound(builder, -5L),
                (NpgsqlParameter)builder.BuildParameter("Id", 42UL)))
        .TheTest
        .ShouldPass<UnsignedOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a small ulong binds as a bigint ({Show(outcome.Small)})", outcome.Small.Value is long small && small == 42L);
            because.ItsTrue($"long.MaxValue as a ulong still fits ({Show(outcome.AtMax)})", long.MaxValue.Equals(outcome.AtMax.Value));
            because.ItsTrue($"one past it stays numeric, unchanged ({Show(outcome.AboveMax)})", ((decimal)AboveLong).Equals(outcome.AboveMax.Value));
            because.ItsTrue($"ulong.MaxValue stays numeric ({Show(outcome.UlongMax)})", ((decimal)ulong.MaxValue).Equals(outcome.UlongMax.Value));
            because.ItsTrue($"a uint always fits ({Show(outcome.Uint)})", ((long)uint.MaxValue).Equals(outcome.Uint.Value));
            because.ItsTrue($"a long is left alone ({Show(outcome.Long)})", (-5L).Equals(outcome.Long.Value));
            because.ItsTrue($"the by-name overload binds the same way ({Show(outcome.ByName)})", 42L.Equals(outcome.ByName.Value) && outcome.ByName.ParameterName == ":Id");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void BindWhatEachColumnKindsFilterCarries()
    {
        When.A<NpgsqlParameterBuilder>("binds the comparisons a filter builds on key, foreign-key and plain ulong columns",
            new NpgsqlParameterBuilder(),
            builder => new ColumnOutcome(
                FromFilter(builder, new TestOrderLineColumns("Id") == 42UL),
                FromFilter(builder, new TestOrderLineColumns("TestOrderId", isForeignKey: true) > 42UL),
                FromFilter(builder, new TestOrderLineColumns("Id") > AboveLong),
                FromFilter(builder, new TestOrderLineColumns("TestOrderId", isForeignKey: true) == AboveLong),
                FromFilter(builder, new TestOrderLineColumns("Key") == 42UL)))
        .TheTest
        .ShouldPass<ColumnOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a key comparison binds a bigint ({Show(outcome.Key)})", 42L.Equals(outcome.Key.Value));
            because.ItsTrue($"a foreign-key comparison binds a bigint ({Show(outcome.ForeignKey)})", 42L.Equals(outcome.ForeignKey.Value));
            because.ItsTrue($"a key range bound above long.MaxValue is saturated to long.MaxValue and binds as a bigint ({Show(outcome.KeyRangeAbove)})", long.MaxValue.Equals(outcome.KeyRangeAbove.Value));
            because.ItsTrue($"a foreign-key equality above long.MaxValue is saturated to long.MaxValue and binds as a bigint, so it matches nothing without scanning ({Show(outcome.ForeignKeyAbove)}) (bam.data#93)", long.MaxValue.Equals(outcome.ForeignKeyAbove.Value));
            because.ItsTrue($"a plain column binds the long mapping it already carries ({Show(outcome.Plain)})", Dao.MapUlongToLong(42UL).Equals(outcome.Plain.Value));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static NpgsqlParameter Bound(NpgsqlParameterBuilder builder, object value) =>
        (NpgsqlParameter)builder.BuildParameter(new ParameterInfo { ColumnName = "Id", Number = 1, Value = value });

    private static NpgsqlParameter FromFilter(NpgsqlParameterBuilder builder, QueryFilter filter) =>
        (NpgsqlParameter)builder.BuildParameter((Comparison)filter.Filters.Single());

    private static string Show(NpgsqlParameter parameter) => $"{parameter.Value}:{parameter.Value?.GetType().Name}";

    private sealed record UnsignedOutcome(NpgsqlParameter Small, NpgsqlParameter AtMax, NpgsqlParameter AboveMax, NpgsqlParameter UlongMax,
        NpgsqlParameter Uint, NpgsqlParameter Long, NpgsqlParameter ByName);

    private sealed record ColumnOutcome(NpgsqlParameter Key, NpgsqlParameter ForeignKey, NpgsqlParameter KeyRangeAbove, NpgsqlParameter ForeignKeyAbove, NpgsqlParameter Plain);
}
