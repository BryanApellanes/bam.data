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
        When.A<TestOrderLineColumns>("compares what <, >, <= and >= bind, as ulong and ulong?, with what == binds on plain, key and foreign-key ulong columns (bam.data#86, #57)",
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
            string[] operators = { "<", ">", "<=", ">=" };
            foreach (RelationalOutcome outcome in outcomes)
            {
                because.ItsTrue($"{outcome.Column}: ulong and ulong? bind the same ({Show(outcome.Ulong)} vs {Show(outcome.Nullable)})", outcome.Ulong.SequenceEqual(outcome.Nullable));
                because.ItsTrue($"{outcome.Column}: below 2^63 each operator keeps its token and binds what == binds ({Show(outcome.Ulong.Take(4).ToArray())})",
                    outcome.Ulong.Take(4).SequenceEqual(operators.Select(oper => (object)(oper + " " + outcome.Equal[0]))));
            }

            RelationalOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue($"a plain column compares the long mapping above 2^63 too, which keeps order ({Show(plain.Ulong.Skip(4).ToArray())})",
                plain.Ulong.Skip(4).SequenceEqual(operators.Select(oper => (object)(oper + " " + Large.MapToLong())))
                && plain.Equal.SequenceEqual(new object[] { Small.MapToLong(), Large.MapToLong() }) && Small.MapToLong() < Large.MapToLong());
            foreach (RelationalOutcome raw in outcomes.Where(outcome => outcome.Column != "plain"))
            {
                because.ItsTrue($"a {raw.Column} column compares the raw value below 2^63 ({raw.Equal[0]}:{raw.Equal[0].GetType().Name})", raw.Equal[0] is ulong small && small == Small);
                because.ItsTrue($"a {raw.Column} column saturates a bound above 2^63: > and >= match nothing, < and <= match everything ({Show(raw.Ulong.Skip(4).ToArray())})",
                    raw.Ulong.Skip(4).SequenceEqual(new object[] { "<= " + long.MaxValue, "> " + long.MaxValue, "<= " + long.MaxValue, "> " + long.MaxValue }));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void BindIsEqualToAndIsNotEqualToLikeTheOperators()
    {
        When.A<TestOrderLineColumns>("compares what IsEqualTo and IsNotEqualTo bind with what == and != bind on plain, key and foreign-key ulong columns (bam.data#92)",
            new TestOrderLineColumns("Key"),
            (_) => new List<EqualityOutcome>
            {
                Equality("plain", () => new TestOrderLineColumns("Key")),
                Equality("key", () => new TestOrderLineColumns("Id")),
                Equality("foreign key", () => new TestOrderLineColumns("TestOrderId", isForeignKey: true)),
            })
        .TheTest
        .ShouldPass<List<EqualityOutcome>>((because, _, outcomes) =>
        {
            foreach (EqualityOutcome outcome in outcomes)
            {
                because.ItsTrue($"{outcome.Column}: IsEqualTo binds what == binds ({Show(outcome.IsEqualTo)} vs {Show(outcome.Equal)})", outcome.IsEqualTo.SequenceEqual(outcome.Equal));
                because.ItsTrue($"{outcome.Column}: IsNotEqualTo binds what != binds ({Show(outcome.IsNotEqualTo)} vs {Show(outcome.NotEqual)})", outcome.IsNotEqualTo.SequenceEqual(outcome.NotEqual));
            }

            EqualityOutcome key = outcomes.Single(outcome => outcome.Column == "key");
            because.ItsTrue($"a key column binds the raw values ({Show(key.IsEqualTo)})", key.IsEqualTo.SequenceEqual(new object[] { Small, Large }));
            EqualityOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue($"a plain column binds the long mapping ({Show(plain.IsEqualTo)})", plain.IsEqualTo.SequenceEqual(new object[] { Small.MapToLong(), Large.MapToLong() }));
            because.ItsTrue($"a value that isn't a ulong passes through ({string.Join(",", outcomes.Select(o => o.NonUlong))})", outcomes.All(o => o.NonUlong.Equals(5L)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void BindUlongOnAFilterBuiltDirectly()
    {
        When.A<QueryFilter<TestItemColumns>>("is built directly, with no KeyColumn property of its own, and compared with ulongs (bam.data#96 r1)",
            new QueryFilter<TestItemColumns>("Age"),
            (_) => new DirectOutcome(
                EqualValue(new QueryFilter<TestItemColumns>("Age").IsEqualTo(Small)),
                EqualValue(new QueryFilter<TestItemColumns>("Age").IsNotEqualTo(Small)),
                EqualValue(new QueryFilter<TestItemColumns>("Age") == Small),
                EqualValue(new QueryFilter<TestItemColumns>("Id").IsEqualTo(Small)),
                EqualValue(new QueryFilter<TestItemColumns>("Id") == Small),
                EqualValue(new QueryFilter<TestOrderLineColumns>("TestOrderId") == Small),
                EqualValue(new QueryFilter<TestOrderLineColumns>("TestOrderId") != Small),
                EqualValue(new QueryFilter<TestOrderLineColumns>("TestOrderId").IsEqualTo(Small)),
                Bound(new QueryFilter<TestOrderLineColumns>("TestOrderId") < Small),
                InValues(new QueryFilter<TestOrderLineColumns>("TestOrderId").In(new[] { Small }))))
        .TheTest
        .ShouldPass<DirectOutcome>((because, _, outcome) =>
        {
            object mapped = Small.MapToLong();
            because.ItsTrue($"on a plain column, IsEqualTo binds the long mapping ({outcome.PlainIsEqualTo})", mapped.Equals(outcome.PlainIsEqualTo));
            because.ItsTrue($"IsNotEqualTo does too ({outcome.PlainIsNotEqualTo})", mapped.Equals(outcome.PlainIsNotEqualTo));
            because.ItsTrue($"and so does == ({outcome.PlainEquals})", mapped.Equals(outcome.PlainEquals));
            because.ItsTrue($"on the key column, read from a new TestItemColumns, IsEqualTo binds the raw value ({outcome.KeyIsEqualTo}:{outcome.KeyIsEqualTo.GetType().Name})", outcome.KeyIsEqualTo is ulong key && key == Small);
            because.ItsTrue($"and so does == ({outcome.KeyEquals}:{outcome.KeyEquals.GetType().Name})", outcome.KeyEquals is ulong equal && equal == Small);
            because.ItsTrue($"on a foreign-key column, found through a new TestOrderLineColumns' DaoType, == binds the raw value ({outcome.ForeignKeyEquals}:{outcome.ForeignKeyEquals.GetType().Name})", outcome.ForeignKeyEquals is ulong fe && fe == Small);
            because.ItsTrue($"and so do != ({outcome.ForeignKeyNotEquals}) and IsEqualTo ({outcome.ForeignKeyIsEqualTo})", outcome.ForeignKeyNotEquals is ulong fn && fn == Small && outcome.ForeignKeyIsEqualTo is ulong fi && fi == Small);
            because.ItsTrue($"< binds it raw too ({outcome.ForeignKeyLess})", outcome.ForeignKeyLess == "< " + Small);
            because.ItsTrue($"and In ({Show(outcome.ForeignKeyIn)})", outcome.ForeignKeyIn.SequenceEqual(new object[] { Small }));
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

    private static EqualityOutcome Equality(string name, Func<TestOrderLineColumns> column) => new EqualityOutcome(
        name,
        new object[] { EqualValue(column() == Small), EqualValue(column() == Large) },
        new object[] { EqualValue(column() != Small), EqualValue(column() != Large) },
        new object[] { EqualValue(column().IsEqualTo(Small)), EqualValue(column().IsEqualTo(Large)) },
        new object[] { EqualValue(column().IsNotEqualTo(Small)), EqualValue(column().IsNotEqualTo(Large)) },
        EqualValue(column().IsEqualTo(5L)));

    private static RelationalOutcome Relational(string name, Func<TestOrderLineColumns> column)
    {
        ulong?[] nullables = { Small, Large };
        return new RelationalOutcome(
            name,
            new object[] { EqualValue(column() == Small), EqualValue(column() == Large) },
            new[] { Small, Large }.SelectMany(value => new object[]
            {
                Bound(column() < value), Bound(column() > value), Bound(column() <= value), Bound(column() >= value),
            }).ToArray(),
            nullables.SelectMany(value => new object[]
            {
                Bound(column() < value), Bound(column() > value), Bound(column() <= value), Bound(column() >= value),
            }).ToArray());
    }

    private static string Bound(QueryFilter filter)
    {
        Comparison comparison = (Comparison)filter.Filters.Single();
        return comparison.Operator + " " + comparison.Value;
    }

    private static object EqualValue(QueryFilter filter) => ((Comparison)filter.Filters.Single()).Value!;

    private static object[] InValues(QueryFilter filter) => ((InComparison)filter.Filters.Single()).Values;

    private static string Show(object[] values) => string.Join(",", values.Select(value => $"{value}:{value.GetType().Name}"));

    private sealed record BindingOutcome(string Column, object[] Equal, object[] InUlong, object[] InObject);

    private sealed record RelationalOutcome(string Column, object[] Equal, object[] Ulong, object[] Nullable);

    private sealed record EqualityOutcome(string Column, object[] Equal, object[] NotEqual, object[] IsEqualTo, object[] IsNotEqualTo, object NonUlong);

    private sealed record DirectOutcome(object PlainIsEqualTo, object PlainIsNotEqualTo, object PlainEquals, object KeyIsEqualTo, object KeyEquals,
        object ForeignKeyEquals, object ForeignKeyNotEquals, object ForeignKeyIsEqualTo, string ForeignKeyLess, object[] ForeignKeyIn);

    private sealed record MixedOutcome(object[] Objects, object[] Longs);
}
