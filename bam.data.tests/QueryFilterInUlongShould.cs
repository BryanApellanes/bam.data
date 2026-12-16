using Bam.Data;
using Bam.Data.Tests.Dao;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Tests;

/// <summary>
/// bam.data#54: an <c>In</c> over a <see cref="ulong"/> column binds the same stored values the equivalent <c>==</c>
/// does, so it matches the same rows. Plain columns map to <see cref="long"/>; key and foreign-key columns stay raw.
/// </summary>
[UnitTestMenu("QueryFilter In over ulong should", Selector = "qfin")]
public class QueryFilterInUlongShould : UnitTestMenuContainer
{
    private const ulong Small = 42UL;
    private const ulong Large = 11784265013196273185UL;

    public QueryFilterInUlongShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
    {
    }

    [UnitTest]
    public void BindWhatEqualsBindsForEveryColumnKind()
    {
        When.A<TestOrderLineColumns>("compares the values In and == bind on plain, key and foreign-key ulong columns",
            new TestOrderLineColumns("Key"),
            (_) => new List<BindingOutcome>
            {
                Bindings("plain", () => new TestOrderLineColumns("Key")),
                Bindings("key", () => new TestOrderLineColumns("Id")),
                Bindings("foreign key", () => new TestOrderLineColumns("TestOrderId", isForeignKey: true)),
            })
        .TheTest
        .ShouldPass<List<BindingOutcome>>((because, _, outcomes) =>
        {
            foreach (BindingOutcome outcome in outcomes)
            {
                because.ItsTrue($"{outcome.Column}: In(ulong[]) binds what == binds ({Show(outcome.InUlong)} vs {Show(outcome.Equal)})",
                    outcome.InUlong.SequenceEqual(outcome.Equal));
                because.ItsTrue($"{outcome.Column}: In(params object[]) with boxed ulongs does too ({Show(outcome.InObject)})",
                    outcome.InObject.SequenceEqual(outcome.Equal));
            }

            BindingOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue("a plain column binds the long mapping, including values at and above 2^63",
                plain.Equal.SequenceEqual(new object[] { Small.MapToLong(), Large.MapToLong() }));
            BindingOutcome foreignKey = outcomes.Single(outcome => outcome.Column == "foreign key");
            because.ItsTrue("a foreign-key column binds the raw values", foreignKey.Equal.SequenceEqual(new object[] { Small, Large }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CompareWithWhatEqualsBindsForEveryColumnKind()
    {
        When.A<TestOrderLineColumns>("compares the values <, >, <= and >= bind with what == binds on plain, key and foreign-key ulong columns (bam.data#86)",
            new TestOrderLineColumns("Key"),
            (_) => new List<RelationalOutcome>
            {
                Relational("plain", () => new TestOrderLineColumns("Key")),
                Relational("key", () => new TestOrderLineColumns("Id")),
                Relational("foreign key", () => new TestOrderLineColumns("TestOrderId", isForeignKey: true)),
            })
        .TheTest
        .ShouldPass<List<RelationalOutcome>>((because, _, outcomes) =>
        {
            foreach (RelationalOutcome outcome in outcomes)
            {
                because.ItsTrue($"{outcome.Column}: <, >, <= and >= each bind what == binds, below and above 2^63 ({Show(outcome.Relational)} vs {Show(outcome.Equal)})",
                    outcome.Relational.SequenceEqual(outcome.Equal.SelectMany(value => Enumerable.Repeat(value, 4))));
            }

            RelationalOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue("a plain column still compares the long mapping, which keeps order", plain.Equal.SequenceEqual(new object[] { Small.MapToLong(), Large.MapToLong() })
                && Small.MapToLong() < Large.MapToLong());
            RelationalOutcome key = outcomes.Single(outcome => outcome.Column == "key");
            because.ItsTrue($"a key column compares the raw ids ({Show(key.Relational)})", key.Relational.SequenceEqual(new object[] { Small, Small, Small, Small, Large, Large, Large, Large }));
            RelationalOutcome foreignKey = outcomes.Single(outcome => outcome.Column == "foreign key");
            because.ItsTrue($"a foreign-key column compares the raw values ({Show(foreignKey.Relational)})", foreignKey.Relational.SequenceEqual(new object[] { Small, Small, Small, Small, Large, Large, Large, Large }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveNonUlongInValuesAlone()
    {
        When.A<TestOrderLineColumns>("builds an In over strings and longs on a plain column",
            new TestOrderLineColumns("Key"),
            (column) => new MixedOutcome(
                InValues(new TestOrderLineColumns("Key").In(new object[] { "a", 5L, 6 })),
                InValues(new TestOrderLineColumns("Key").In(new long[] { 7L, 8L }))))
        .TheTest
        .ShouldPass<MixedOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"objects that aren't ulongs pass through ({Show(outcome.Objects)})", outcome.Objects.SequenceEqual(new object[] { "a", 5L, 6 }));
            because.ItsTrue($"longs pass through ({Show(outcome.Longs)})", outcome.Longs.SequenceEqual(new object[] { 7L, 8L }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static BindingOutcome Bindings(string name, Func<TestOrderLineColumns> column) => new BindingOutcome(
        name,
        new object[] { EqualValue(column() == Small), EqualValue(column() == Large) },
        InValues(column().In(new[] { Small, Large })),
        InValues(column().In(new object[] { Small, Large })));

    private static RelationalOutcome Relational(string name, Func<TestOrderLineColumns> column) => new RelationalOutcome(
        name,
        new object[] { EqualValue(column() == Small), EqualValue(column() == Large) },
        new[] { Small, Large }.SelectMany(value => new object[]
        {
            EqualValue(column() < value), EqualValue(column() > value), EqualValue(column() <= value), EqualValue(column() >= value),
        }).ToArray());

    private static object EqualValue(QueryFilter filter) => ((Comparison)filter.Filters.Single()).Value!;

    private static object[] InValues(QueryFilter filter) => ((InComparison)filter.Filters.Single()).Values;

    private static string Show(object[] values) => string.Join(",", values.Select(value => $"{value}:{value.GetType().Name}"));

    private sealed record BindingOutcome(string Column, object[] Equal, object[] InUlong, object[] InObject);

    private sealed record RelationalOutcome(string Column, object[] Equal, object[] Relational);

    private sealed record MixedOutcome(object[] Objects, object[] Longs);
}
