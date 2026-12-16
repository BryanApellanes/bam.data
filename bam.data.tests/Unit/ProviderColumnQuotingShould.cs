using System.Data.Common;
using Bam.Data.FirebirdSql;
using Bam.Data.MySql;
using Bam.Data.Npgsql;
using Bam.Data.Tests.Dao;
using Bam.Test;
using FirebirdSql.Data.FirebirdClient;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#83: a Postgres, MySQL or Firebird database quotes column names its provider's way whichever constructor
/// built it. Before the fix, the connection-string and parameterless constructors fell back to the base class's
/// <c>[Name]</c> form, so every Where failed on Postgres with <c>syntax error at or near "["</c>.
/// </summary>
[UnitTestMenu("Provider column quoting should", "pcq")]
public class ProviderColumnQuotingShould : UnitTestMenuContainer
{
    private const string PostgresConnectionString = "Host=localhost;Port=5432;Database=bamtest;Username=postgres;Password=unused";
    private const string MySqlConnectionString = "Server=localhost;Database=bamtest;Uid=root;Pwd=unused";
    private const string FirebirdConnectionString = "DataSource=localhost;Database=bamtest;User=SYSDBA;Password=unused";

    [UnitTest]
    public void QuotePostgresColumnsFromEveryConstructor()
    {
        AssertQuoting("Postgres", "\"Name\"",
            new Built("connection string", new NpgsqlDatabase(PostgresConnectionString)),
            new Built("parameterless", new NpgsqlDatabase()),
            new Built("server and database", new NpgsqlDatabase("localhost", "bamtest", credentials: null)),
            new Built("PostgresDatabase from a connection string", new Bam.Data.Postgres.PostgresDatabase(PostgresConnectionString)));
    }

    [UnitTest]
    public void QuoteMySqlColumnsFromEveryConstructor()
    {
        AssertQuoting("MySQL", "Name",
            new Built("connection string", new MySqlDatabase(MySqlConnectionString)),
            new Built("parameterless", new MySqlDatabase()),
            new Built("server and database", new MySqlDatabase("localhost", "bamtest", credentials: null!)));
    }

    [UnitTest]
    public void QuoteFirebirdColumnsFromEveryConstructor()
    {
        AssertQuoting("Firebird", "\"Name\"",
            new Built("connection string", new FirebirdSqlDatabase(FirebirdConnectionString)),
            new Built("parameterless", new FirebirdSqlDatabase()),
            new Built("server and database", new FirebirdSqlDatabase("localhost", "bamtest", credentials: null!)));
    }

    [UnitTest]
    public void RegisterTheFirebirdClientFromAConnectionString()
    {
        When.A<FirebirdSqlDatabase>("is built from a connection string",
            () => new FirebirdSqlDatabase(FirebirdConnectionString),
            (database) => database.ServiceProvider?.Get<DbProviderFactory>()?.GetType().Name ?? "none")
        .TheTest
        .ShouldPass<string>((because, factory) =>
        {
            because.ItsTrue($"its provider factory is the Firebird client's ({factory})", factory == typeof(FirebirdClientFactory).Name);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CallTheServerNameConstructorInTheServerRows()
    {
        When.A<NpgsqlDatabase>("is built with a server, a database and credentials: null",
            () => new NpgsqlDatabase("localhost", "bamtest", credentials: null),
            (database) => new ServerRowOutcome(database.ConnectionStringResolver != null, database.ConnectionName))
        .TheTest
        .ShouldPass<ServerRowOutcome>((because, outcome) =>
        {
            because.ItsTrue("the server-name constructor ran: it set a connection string resolver", outcome.HasResolver);
            because.ItsTrue($"and named the connection after the database ({outcome.ConnectionName})", outcome.ConnectionName == "bamtest");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static void AssertQuoting(string provider, string quotedName, params Built[] databases)
    {
        When.A<Built[]>($"{provider} databases are built from each constructor",
            () => databases,
            (built) => built.Select(item => new QuotingOutcome(item.How, Database.ColumnNames(typeof(TestItem), item.Database))).ToList())
        .TheTest
        .ShouldPass<List<QuotingOutcome>>((because, outcomes) =>
        {
            foreach (QuotingOutcome outcome in outcomes)
            {
                because.ItsTrue($"built from {outcome.How}, the column list has no [ ] ({outcome.ColumnList})", !outcome.ColumnList.Contains('[') && !outcome.ColumnList.Contains(']'));
                because.ItsTrue($"built from {outcome.How}, Name is written {quotedName}", outcome.ColumnList.Split(',').Select(column => column.Trim()).Contains(quotedName));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record Built(string How, Database Database);

    private sealed record QuotingOutcome(string How, string ColumnList);

    private sealed record ServerRowOutcome(bool HasResolver, string? ConnectionName);
}
