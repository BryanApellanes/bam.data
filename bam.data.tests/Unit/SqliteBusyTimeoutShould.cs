using System.Data.SQLite;
using System.Diagnostics;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#77: a SQLite read that overlaps another connection's write waits for it instead of failing at once with
/// "database is locked".
/// </summary>
[UnitTestMenu("SQLite busy timeout should", "sqbusy")]
public class SqliteBusyTimeoutShould : UnitTestMenuContainer
{
    [UnitTest]
    public void WaitForAnotherConnectionsWriteInsteadOfFailing()
    {
        SQLiteDatabase db = new SQLiteDatabase(TempDirectory(), "BusyTest");
        When.A<SQLiteDatabase>("reads while another connection holds an exclusive write lock it releases after 400 ms",
            db,
            database =>
            {
                try
                {
                    database.ExecuteSql("CREATE TABLE Item (Name TEXT)");
                    database.ExecuteSql("INSERT INTO Item (Name) VALUES ('before')");
                    using SQLiteConnection locker = new SQLiteConnection(database.ConnectionString);
                    locker.Open();
                    using (SQLiteCommand begin = new SQLiteCommand("BEGIN EXCLUSIVE; INSERT INTO Item (Name) VALUES ('during');", locker))
                    {
                        begin.ExecuteNonQuery();
                    }

                    // A dedicated thread, not Task.Run: the read below blocks its thread, and a pooled release can sit
                    // queued behind it for seconds.
                    Thread release = new Thread(() =>
                    {
                        Thread.Sleep(400);
                        using SQLiteCommand commit = new SQLiteCommand("COMMIT", locker);
                        commit.ExecuteNonQuery();
                    });
                    release.Start();

                    Stopwatch waited = Stopwatch.StartNew();
                    string? error = null;
                    string[] names = Array.Empty<string>();
                    try
                    {
                        names = database.QuerySingleColumn<string>("SELECT Name FROM Item ORDER BY Name").ToArray();
                    }
                    catch (Exception ex)
                    {
                        error = ex.GetBaseException().Message;
                    }

                    waited.Stop();
                    release.Join();
                    return new BusyOutcome(error, names, waited.ElapsedMilliseconds, database.ConnectionString ?? string.Empty);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    Cleanup(database);
                }
            })
        .TheTest
        .ShouldPass<BusyOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the read doesn't fail with a lock error ({outcome.Error})", outcome.Error is null);
            because.ItsTrue($"it waited for the writer, and no longer than the timeout ({outcome.WaitedMs} ms)",
                outcome.WaitedMs >= 300 && outcome.WaitedMs < SQLiteDatabase.BusyTimeoutMilliseconds);
            because.ItsTrue($"and then read the committed rows ({string.Join(",", outcome.Names)})", outcome.Names.SequenceEqual(new[] { "before", "during" }));
            because.ItsTrue($"the connection string carries the busy timeout ({outcome.ConnectionString})",
                outcome.ConnectionString.Contains($"BusyTimeout={SQLiteDatabase.BusyTimeoutMilliseconds}", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void BuildEveryConnectionStringFromOneSource()
    {
        When.A<string>("builds connection strings from a file and from a directory and connection name",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase fromFile = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "a.sqlite")));
                SQLiteDatabase fromName = new SQLiteDatabase(directory, "b");
                return new[] { fromFile.ConnectionString, fromName.ConnectionString, SQLiteDatabase.ConnectionStringFor(Path.Combine(directory, "c.sqlite")) };
            })
        .TheTest
        .ShouldPass<string[]>((because, _, strings) =>
        {
            because.ItsTrue($"every one carries the same busy timeout ({string.Join(" | ", strings)})",
                strings.All(s => s.Contains($"BusyTimeout={SQLiteDatabase.BusyTimeoutMilliseconds};", StringComparison.Ordinal)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string TempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(SQLiteDatabase db)
    {
        try
        {
            string dir = Path.GetDirectoryName(db.DatabaseFile?.FullName) ?? string.Empty;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch
        {
            // best effort cleanup
        }
    }

    private sealed record BusyOutcome(string? Error, string[] Names, long WaitedMs, string ConnectionString);
}
