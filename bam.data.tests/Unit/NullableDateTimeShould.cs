using System.Data;
using System.Data.SQLite;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#112: <c>Dao.GetDateTimeValue</c> returns null for a NULL column, so a nullable DateTime property reads back
/// null instead of <see cref="DateTime.MinValue"/>.
/// </summary>
[UnitTestMenu("Nullable DateTime columns should", "nulldt")]
public class NullableDateTimeShould : UnitTestMenuContainer
{
    [UnitTest]
    public void ReadANullColumnBackAsNull()
    {
        When.A<string>("hydrates DAOs from rows holding NULL, a DateTime and date text",
            "rows",
            _ =>
            {
                DateTime claimed = new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc);
                DataTable table = new DataTable();
                table.Columns.Add("ClaimedUtc", typeof(object));
                table.Rows.Add(DBNull.Value);
                table.Rows.Add(claimed);
                table.Rows.Add("2026-12-18 09:30:00");
                return new RowOutcome(
                    new ClaimDao(table.Rows[0]).ClaimedUtc,
                    new ClaimDao(table.Rows[1]).ClaimedUtc,
                    new ClaimDao(table.Rows[2]).ClaimedUtc,
                    claimed);
            })
        .TheTest
        .ShouldPass<RowOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a NULL column reads back null ({outcome.FromNull?.ToString("o") ?? "null"})", outcome.FromNull == null);
            because.ItsTrue($"a DateTime reads back unchanged ({outcome.FromDateTime:o})", outcome.FromDateTime == outcome.Expected);
            because.ItsTrue($"date text still parses ({outcome.FromText:o})", outcome.FromText.HasValue && outcome.FromText.Value.Year == 2026 && outcome.FromText.Value.Hour == 9);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RoundTripANullDateTimeThroughASqliteFile()
    {
        When.A<string>("saves a NULL and a set ClaimedUtc to a SQLite file and reads both back",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "claims.db")));
                try
                {
                    database.ExecuteSql("CREATE TABLE Claim (Id INTEGER PRIMARY KEY, ClaimedUtc DATETIME NULL)");
                    database.ExecuteSql("INSERT INTO Claim (Id, ClaimedUtc) VALUES (1, NULL)");
                    database.ExecuteSql("INSERT INTO Claim (Id, ClaimedUtc) VALUES (2, '2026-12-18 09:30:00')");
                    DataTable table = new DataTable();
                    using (SQLiteConnection connection = new SQLiteConnection(database.ConnectionString))
                    {
                        connection.Open();
                        using SQLiteCommand command = new SQLiteCommand("SELECT ClaimedUtc FROM Claim ORDER BY Id", connection);
                        using SQLiteDataReader reader = command.ExecuteReader();
                        table.Load(reader);
                    }
                    return new FileOutcome(new ClaimDao(table.Rows[0]).ClaimedUtc, new ClaimDao(table.Rows[1]).ClaimedUtc);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<FileOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the unclaimed row reads back null ({outcome.Unclaimed?.ToString("o") ?? "null"})", outcome.Unclaimed == null);
            because.ItsTrue($"the claimed row reads back its time ({outcome.Claimed:o})",
                outcome.Claimed.HasValue && outcome.Claimed.Value.Date == new DateTime(2026, 12, 18) && outcome.Claimed.Value.Hour == 9 && outcome.Claimed.Value.Minute == 30);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string TempDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam-nulldt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record RowOutcome(DateTime? FromNull, DateTime? FromDateTime, DateTime? FromText, DateTime Expected);
    private sealed record FileOutcome(DateTime? Unclaimed, DateTime? Claimed);

    /// <summary>
    /// The shape codegen produces for a nullable DateTime column, like lumberjack.live's ClaimedUtc.
    /// </summary>
    [Table("Claim", "NullableDateTime")]
    private sealed class ClaimDao : Bam.Data.Dao
    {
        public ClaimDao(DataRow row) : base(row)
        {
        }

        [Column(Name = "ClaimedUtc", DbDataType = "DateTime", MaxLength = "8", AllowNull = true)]
        public DateTime? ClaimedUtc
        {
            get => GetDateTimeValue("ClaimedUtc");
            set => SetValue("ClaimedUtc", value!);
        }

        public override IQueryFilter GetUniqueFilter()
        {
            QueryFilter filter = new QueryFilter("ClaimedUtc") == (ClaimedUtc?.ToString("o") ?? string.Empty);
            return filter;
        }
    }
}
