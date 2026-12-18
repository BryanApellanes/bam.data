using Bam.Data.Npgsql;
using Bam.Data.Postgres;
using Bam.Data.Tests.Dao;
using Bam.Data.Tests.Helpers;
using Bam.Test;
using Bam.Test.Integration;
using Npgsql;

namespace Bam.Data.Tests.Integration;

/// <summary>
/// bam.data#91: a key comparison on Postgres binds a bigint, so the planner can use the primary-key index, and keys on
/// either side of <see cref="long.MaxValue"/> still match the right rows.
/// </summary>
[IntegrationTestMenu("Postgres unsigned keys should", "pgu")]
public class PostgresUnsignedKeyShould : IntegrationTestMenuContainer
{
    private const string ContainerName = "bam-data-test-postgres";
    private const string Password = "BamTest1!";
    private const ulong AboveLong = (ulong)long.MaxValue + 1;

    [IntegrationTest]
    public void CompareKeysWithTheIndexAndTheRightRows()
    {
        NpgsqlConnection.ClearAllPools();
        PostgresDatabase db = new PostgresDatabase("localhost", "bamtest", new NpgsqlCredentials { UserId = "postgres", Password = Password });
        PodmanContainerHelper.WaitForReady(ContainerName, 60, () =>
        {
            using NpgsqlConnection conn = new NpgsqlConnection(db.ConnectionString);
            conn.Open();
            return true;
        });
        db.TryEnsureSchema<TestItem>();
        db.ExecuteSql("DELETE FROM TestItem");

        When.A<PostgresDatabase>("saves three items, queries their keys above and below long.MaxValue, and explains a key comparison with each binding",
            db,
            database =>
            {
                List<ulong> ids = new List<ulong>();
                foreach (string name in new[] { "first", "second", "third" })
                {
                    TestItem item = new TestItem(database) { Name = name, Quantity = 1, Price = 1m, IsActive = true, Created = DateTime.Now };
                    item.Save(database);
                    ids.Add(item.Id!.Value);
                }

                ulong first = ids[0];
                ulong second = ids[1];
                return new KeyOutcome(
                    TestItem.Where(c => c.Id > first, null, database).Count,
                    TestItem.Where(c => c.Id < AboveLong, null, database).Count,
                    TestItem.Where(c => c.Id > AboveLong, null, database).Count,
                    TestItem.Where(c => c.Id == first, null, database).Select(item => item.Name).SingleOrDefault(),
                    TestItem.Where(c => c.Id == second, null, database).Select(item => item.Name).SingleOrDefault(),
                    TestItem.GetById(second, database)?.Name,
                    TestItem.Where(c => c.Id == AboveLong, null, database).Count,
                    TestItem.Where(c => c.Id > (object)AboveLong, null, database).Count,
                    TestItem.Where(c => c.Id != AboveLong, null, database).Count,
                    TestItem.Where(c => c.Id.In(new[] { first, AboveLong }), null, database).Select(item => item.Name ?? string.Empty).ToArray(),
                    Plan(database, new NpgsqlParameterBuilder().BuildParameter(new ParameterInfo { ColumnName = "Id", Number = 1, Value = first })),
                    Plan(database, new NpgsqlParameter(":Id1", Convert.ToDecimal(first))),
                    FilterPlan(database, new TestItemColumns("Id") == AboveLong),
                    FilterPlan(database, new TestItemColumns("Id").In(new[] { first, AboveLong })));
            })
        .TheTest
        .ShouldPass<KeyOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"Id > the first key finds the other two ({outcome.AboveFirst})", outcome.AboveFirst == 2);
            because.ItsTrue($"Id < a bound above long.MaxValue finds every row ({outcome.BelowAboveLong})", outcome.BelowAboveLong == 3);
            because.ItsTrue($"and Id > it finds none ({outcome.AboveAboveLong})", outcome.AboveAboveLong == 0);
            because.ItsTrue($"Id == each key finds its row ({outcome.EqualFirst}, {outcome.EqualSecond})", outcome.EqualFirst == "first" && outcome.EqualSecond == "second");
            because.ItsTrue($"and so does GetById ({outcome.ById})", outcome.ById == "second");
            because.ItsTrue($"a key above long.MaxValue, saturated to > long.MaxValue as a bigint, matches nothing and doesn't throw ({outcome.EqualAboveLong}) (bam.data#93)", outcome.EqualAboveLong == 0);
            because.ItsTrue($"Id > a boxed bound above long.MaxValue finds none ({outcome.BoxedAboveLong})", outcome.BoxedAboveLong == 0);
            because.ItsTrue($"Id != a key above long.MaxValue finds every row ({outcome.NotEqualAboveLong})", outcome.NotEqualAboveLong == 3);
            because.ItsTrue($"In with a key above long.MaxValue finds the key in range ({string.Join(",", outcome.InWithAboveLong)})", outcome.InWithAboveLong.SequenceEqual(new[] { "first" }));
            because.ItsTrue($"the builder's binding lets Id > :p use the primary-key index ({outcome.BuilderPlan})", outcome.BuilderPlan.Contains("Index") && !outcome.BuilderPlan.Contains("Seq Scan"));
            because.ItsTrue($"a numeric binding, as before, can't ({outcome.NumericPlan})", outcome.NumericPlan.Contains("Seq Scan"));
            because.ItsTrue($"Id == a key above long.MaxValue, as the filter builds it, uses the index instead of scanning ({outcome.EqualAboveLongPlan}) (bam.data#93)",
                outcome.EqualAboveLongPlan.Contains("Index") && !outcome.EqualAboveLongPlan.Contains("Seq Scan"));
            because.ItsTrue($"and so does an In with one ({outcome.InWithAboveLongPlan})", outcome.InWithAboveLongPlan.Contains("Index") && !outcome.InWithAboveLongPlan.Contains("Seq Scan"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    /// <summary>
    /// The plan for <c>Id &gt; :Id1</c> with sequential scans priced out, so the planner takes an index whenever one
    /// applies to the comparison as bound.
    /// </summary>
    private static string Plan(PostgresDatabase database, System.Data.Common.DbParameter parameter)
    {
        return Plan(database, "\"Id\" > :Id1", new[] { parameter });
    }

    /// <summary>
    /// The plan for the single comparison <paramref name="filter"/> builds on the key column, bound by
    /// <see cref="NpgsqlParameterBuilder"/> as a query would bind it.
    /// </summary>
    private static string FilterPlan(PostgresDatabase database, QueryFilter filter)
    {
        NpgsqlParameterBuilder builder = new NpgsqlParameterBuilder();
        IFilterToken token = filter.Filters.Single();
        if (token is InComparison inComparison)
        {
            System.Data.Common.DbParameter[] parameters = inComparison.Values.Select((value, index) => builder.BuildParameter(":In" + index, value)).ToArray();
            return Plan(database, "\"Id\" IN (" + string.Join(", ", parameters.Select(parameter => parameter.ParameterName)) + ")", parameters);
        }

        Comparison comparison = (Comparison)token;
        System.Data.Common.DbParameter bound = builder.BuildParameter(comparison);
        bound.ParameterName = ":Id1";
        return Plan(database, "\"Id\" " + comparison.Operator + " :Id1", new[] { bound });
    }

    private static string Plan(PostgresDatabase database, string where, System.Data.Common.DbParameter[] parameters)
    {
        using NpgsqlConnection conn = new NpgsqlConnection(database.ConnectionString);
        conn.Open();
        using (NpgsqlCommand off = new NpgsqlCommand("SET enable_seqscan = off", conn))
        {
            off.ExecuteNonQuery();
        }

        using NpgsqlCommand explain = new NpgsqlCommand("EXPLAIN SELECT * FROM TestItem WHERE " + where, conn);
        explain.Parameters.AddRange(parameters);
        using NpgsqlDataReader reader = explain.ExecuteReader();
        List<string> lines = new List<string>();
        while (reader.Read())
        {
            lines.Add(reader.GetString(0));
        }

        return string.Join(" | ", lines);
    }

    private sealed record KeyOutcome(int AboveFirst, int BelowAboveLong, int AboveAboveLong, string? EqualFirst, string? EqualSecond, string? ById, int EqualAboveLong, int BoxedAboveLong, int NotEqualAboveLong, string[] InWithAboveLong, string BuilderPlan, string NumericPlan, string EqualAboveLongPlan, string InWithAboveLongPlan);
}
