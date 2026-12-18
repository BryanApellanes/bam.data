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
                because.ItsTrue($"{outcome.Column}: In(ulong[]) binds what == binds ({Show(outcome.InUlong)} vs {outcome.SmallEqual})",
                    outcome.InUlong[0].Equals(outcome.SmallEqual));
                because.ItsTrue($"{outcome.Column}: In(params object[]) with boxed ulongs binds what In(ulong[]) binds ({Show(outcome.InObject)})",
                    outcome.InObject.SequenceEqual(outcome.InUlong));
            }

            BindingOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue($"a plain column binds the long mapping, including values at and above 2^63 ({Show(plain.InUlong)}; {plain.LargeEqual})",
                plain.InUlong.SequenceEqual(new object[] { Small.MapToLong(), Large.MapToLong() }) && plain.LargeEqual == "= " + Large.MapToLong()
                && plain.InOnlyLarge == "IN " + Large.MapToLong());
            foreach (BindingOutcome raw in outcomes.Where(outcome => outcome.Column != "plain"))
            {
                because.ItsTrue($"a {raw.Column} column binds the raw value below 2^63 ({raw.SmallEqual}:{raw.SmallEqual.GetType().Name})", raw.SmallEqual is ulong small && small == Small);
                because.ItsTrue($"a {raw.Column} column's == above 2^63 matches nothing, without scanning ({raw.LargeEqual}) (bam.data#93)", raw.LargeEqual == "> " + long.MaxValue);
                because.ItsTrue($"a {raw.Column} column's In leaves out a value above 2^63 ({Show(raw.InUlong)})", raw.InUlong.SequenceEqual(new object[] { Small }));
                because.ItsTrue($"and matches nothing when no value is left ({raw.InOnlyLarge})", raw.InOnlyLarge == "> " + long.MaxValue);
            }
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
            because.ItsTrue($"a key column binds the raw value, and saturates one above 2^63 ({Show(key.IsEqualTo)}; {Show(key.IsNotEqualTo)})",
                key.IsEqualTo.SequenceEqual(new object[] { "= " + Small, "> " + long.MaxValue }) && key.IsNotEqualTo.SequenceEqual(new object[] { "<> " + Small, "<= " + long.MaxValue }));
            EqualityOutcome plain = outcomes.Single(outcome => outcome.Column == "plain");
            because.ItsTrue($"a plain column binds the long mapping ({Show(plain.IsEqualTo)})", plain.IsEqualTo.SequenceEqual(new object[] { "= " + Small.MapToLong(), "= " + Large.MapToLong() }));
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
    public void CompareBoxedUlongsLikeUlongs()
    {
        When.A<TestOrderLineColumns>("compares what <, >, <= and >= bind for a boxed ulong with what they bind for a ulong on plain, key and foreign-key columns (bam.data#93)",
            new TestOrderLineColumns("Key"),
            (_) => new List<BoxedOutcome>
            {
                Boxed("plain", () => new TestOrderLineColumns("Key")),
                Boxed("key", () => new TestOrderLineColumns("Id")),
                Boxed("foreign key", () => new TestOrderLineColumns("TestOrderId", isForeignKey: true)),
            })
        .TheTest
        .ShouldPass<List<BoxedOutcome>>((because, _, outcomes) =>
        {
            foreach (BoxedOutcome outcome in outcomes)
            {
                because.ItsTrue($"{outcome.Column}: a boxed ulong binds what the ulong binds ({Show(outcome.Object)} vs {Show(outcome.Ulong)})", outcome.Object.SequenceEqual(outcome.Ulong));
                because.ItsTrue($"{outcome.Column}: a value that isn't a ulong passes through ({outcome.NonUlong})", outcome.NonUlong == "< 5");
            }

            BoxedOutcome key = outcomes.Single(outcome => outcome.Column == "key");
            because.ItsTrue($"on a key column, > a boxed bound above 2^63 matches nothing instead of every row ({key.Object[5]})", key.Object[5] == "> " + long.MaxValue);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void BindUlongOnAnUntypedFilter()
    {
        When.A<QueryFilter>("is an untyped QueryFilter, or a typed one held as a QueryFilter, compared with ulongs (bam.data#93)",
            new QueryFilter("Id"),
            (_) =>
            {
                ulong? large = Large;
                return new UntypedOutcome(
                    EqualValue(new QueryFilter("Id") == Small),
                    EqualValue(new QueryFilter("Id").IsEqualTo(Small)),
                    new[]
                    {
                        Bound(new QueryFilter("Id") == Large), Bound(new QueryFilter("Id") != Large), Bound(new QueryFilter("Id") < Large),
                        Bound(new QueryFilter("Id") > Large), Bound(new QueryFilter("Id") <= Large), Bound(new QueryFilter("Id") >= Large),
                    },
                    new[] { Bound(new QueryFilter("Id") == large), Bound(new QueryFilter("Id") > large), Bound(new QueryFilter("Id").IsEqualTo(Large)) },
                    Bound(new QueryFilter("Id") >= Small),
                    EqualValue(new QueryFilter("Id").IsEqualTo(5L)),
                    new[] { Bound(Held(new TestOrderLineColumns("Key")) == Small), Bound(Held(new TestOrderLineColumns("Key")) < Large) },
                    Bound(Held(new TestOrderLineColumns("Id")) == Large));
            })
        .TheTest
        .ShouldPass<UntypedOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"== binds the value raw, as a key column holds it ({outcome.EqualsValue}:{outcome.EqualsValue.GetType().Name})", outcome.EqualsValue is ulong equal && equal == Small);
            because.ItsTrue($"and so does IsEqualTo, which mapped it before ({outcome.IsEqualTo}:{outcome.IsEqualTo.GetType().Name})", outcome.IsEqualTo is ulong isEqual && isEqual == Small);
            because.ItsTrue($"above 2^63 every operator saturates ({string.Join(", ", outcome.Large)})", outcome.Large.SequenceEqual(new[]
            {
                "> " + long.MaxValue, "<= " + long.MaxValue, "<= " + long.MaxValue, "> " + long.MaxValue, "<= " + long.MaxValue, "> " + long.MaxValue,
            }));
            because.ItsTrue($"and so do ulong? and IsEqualTo ({string.Join(", ", outcome.LargeOther)})", outcome.LargeOther.All(bound => bound == "> " + long.MaxValue));
            because.ItsTrue($"below 2^63 a range keeps its operator ({outcome.SmallRange})", outcome.SmallRange == ">= " + Small);
            because.ItsTrue($"a value that isn't a ulong passes through ({outcome.NonUlong})", outcome.NonUlong.Equals(5L));
            because.ItsTrue($"a plain typed column held as a QueryFilter still binds the long mapping ({string.Join(", ", outcome.HeldPlain)})",
                outcome.HeldPlain.SequenceEqual(new[] { "= " + Small.MapToLong(), "< " + Large.MapToLong() }));
            because.ItsTrue($"and a key column held as one still saturates ({outcome.HeldKey})", outcome.HeldKey == "> " + long.MaxValue);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void PassANullUlongBoundThroughOnATypedFilter()
    {
        When.A<TestOrderLineColumns>("compares a typed column with a null ulong? bound, as the untyped operators already allow (bam.data#98 r1)",
            new TestOrderLineColumns("Key"),
            (_) =>
            {
                ulong? none = null;
                return new[]
                {
                    Bound(new TestOrderLineColumns("Key") < none), Bound(new TestOrderLineColumns("Key") > none),
                    Bound(new TestOrderLineColumns("Key") <= none), Bound(new TestOrderLineColumns("Key") >= none),
                    Bound(new QueryFilter("Key") < none),
                };
            })
        .TheTest
        .ShouldPass<string[]>((because, _, bounds) =>
        {
            because.ItsTrue($"each operator keeps its token and passes the null through instead of throwing ({string.Join(", ", bounds)})",
                bounds.SequenceEqual(new[] { "< ", "> ", "<= ", ">= ", "< " }));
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
        EqualValue(column() == Small),
        Bound(column() == Large),
        InValues(column().In(new[] { Small, Large })),
        InValues(column().In(new object[] { Small, Large })),
        Describe(column().In(new[] { Large })));

    private static EqualityOutcome Equality(string name, Func<TestOrderLineColumns> column) => new EqualityOutcome(
        name,
        new object[] { Bound(column() == Small), Bound(column() == Large) },
        new object[] { Bound(column() != Small), Bound(column() != Large) },
        new object[] { Bound(column().IsEqualTo(Small)), Bound(column().IsEqualTo(Large)) },
        new object[] { Bound(column().IsNotEqualTo(Small)), Bound(column().IsNotEqualTo(Large)) },
        EqualValue(column().IsEqualTo(5L)));

    private static BoxedOutcome Boxed(string name, Func<TestOrderLineColumns> column) => new BoxedOutcome(
        name,
        new[] { Small, Large }.SelectMany(value => new[]
        {
            Bound(column() < value), Bound(column() > value), Bound(column() <= value), Bound(column() >= value),
        }).ToArray(),
        new object[] { Small, Large }.SelectMany(value => new[]
        {
            Bound(column() < value), Bound(column() > value), Bound(column() <= value), Bound(column() >= value),
        }).ToArray(),
        Bound(column() < (object)5L));

    private static QueryFilter Held(QueryFilter filter) => filter;

    private static string Describe(QueryFilter filter)
    {
        IFilterToken token = filter.Filters.Single();
        return token is InComparison inComparison ? "IN " + string.Join(",", inComparison.Values) : Bound(filter);
    }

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

    private sealed record BindingOutcome(string Column, object SmallEqual, string LargeEqual, object[] InUlong, object[] InObject, string InOnlyLarge);

    private sealed record BoxedOutcome(string Column, string[] Ulong, string[] Object, string NonUlong);

    private sealed record UntypedOutcome(object EqualsValue, object IsEqualTo, string[] Large, string[] LargeOther, string SmallRange, object NonUlong, string[] HeldPlain, string HeldKey);

    private sealed record RelationalOutcome(string Column, object[] Equal, object[] Ulong, object[] Nullable);

    private sealed record EqualityOutcome(string Column, object[] Equal, object[] NotEqual, object[] IsEqualTo, object[] IsNotEqualTo, object NonUlong);

    private sealed record DirectOutcome(object PlainIsEqualTo, object PlainIsNotEqualTo, object PlainEquals, object KeyIsEqualTo, object KeyEquals,
        object ForeignKeyEquals, object ForeignKeyNotEquals, object ForeignKeyIsEqualTo, string ForeignKeyLess, object[] ForeignKeyIn);

    private sealed record MixedOutcome(object[] Objects, object[] Longs);
}
