using System.Data.SQLite;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#79 and bam.data#80: <see cref="SQLiteDatabase.FromConnectionString"/> and <see cref="SQLiteDatabase.FromFile(FileInfo)"/>
/// open the file they're given, report it as <see cref="SQLiteDatabase.DatabaseFile"/>, and keep the caller's options.
/// </summary>
[UnitTestMenu("SQLite factories should", "sqfactory")]
public class SqliteFactoriesShould : UnitTestMenuContainer
{
    [UnitTest]
    public void OpenTheFileAConnectionStringNamesWithItsOptions()
    {
        When.A<string>("builds a database from a connection string naming app.db with BusyTimeout=9000 and WAL, and writes a row",
            () => TempDirectory(),
            directory =>
            {
                string path = Path.Combine(directory, "app.db");
                SQLiteDatabase database = SQLiteDatabase.FromConnectionString($"Data Source={path};BusyTimeout=9000;Journal Mode=Wal");
                try
                {
                    database.ExecuteSql("CREATE TABLE Item (Name TEXT)");
                    database.ExecuteSql("INSERT INTO Item (Name) VALUES ('kept')");
                    SQLiteConnectionStringBuilder used = new SQLiteConnectionStringBuilder(database.ConnectionString);
                    return new ConnectionStringOutcome(path, database.DatabaseFile.FullName, database.ConnectionName ?? string.Empty, used.DataSource, used.BusyTimeout,
                        used.JournalMode.ToString(), ReadNames(path), File.Exists(Path.Combine(directory, "app.sqlite")));
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<ConnectionStringOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"DatabaseFile is the file the string names ({outcome.DatabaseFile})", outcome.DatabaseFile == outcome.Path);
            because.ItsTrue($"the connection opens that file ({outcome.DataSource})", outcome.DataSource == outcome.Path);
            because.ItsTrue($"ConnectionName is its name ({outcome.ConnectionName})", outcome.ConnectionName == "app");
            because.ItsTrue($"the caller's BusyTimeout is kept ({outcome.BusyTimeout})", outcome.BusyTimeout == 9000);
            because.ItsTrue($"and so is its journal mode ({outcome.JournalMode})", outcome.JournalMode == SQLiteJournalModeEnum.Wal.ToString());
            because.ItsTrue($"the row went into app.db itself ({string.Join(",", outcome.NamesInFile)})", outcome.NamesInFile.SequenceEqual(new[] { "kept" }));
            because.ItsTrue("and no app.sqlite was made beside it", !outcome.SqliteSiblingExists);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AddTheBusyTimeoutAndAFullPathWhenTheStringLeavesThemOut()
    {
        When.A<string>("builds a database from a connection string with a relative Data Source and no BusyTimeout",
            () => TempDirectory(),
            directory =>
            {
                string original = Environment.CurrentDirectory;
                try
                {
                    Environment.CurrentDirectory = directory;
                    SQLiteDatabase database = SQLiteDatabase.FromConnectionString("Data Source=relative.db");
                    SQLiteConnectionStringBuilder used = new SQLiteConnectionStringBuilder(database.ConnectionString);
                    return new DefaultsOutcome(Path.Combine(directory, "relative.db"), used.DataSource, database.DatabaseFile.FullName, used.BusyTimeout);
                }
                finally
                {
                    Environment.CurrentDirectory = original;
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<DefaultsOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the relative path becomes the full path in the connection string ({outcome.DataSource})", outcome.DataSource == outcome.Expected);
            because.ItsTrue($"and in DatabaseFile ({outcome.DatabaseFile})", outcome.DatabaseFile == outcome.Expected);
            because.ItsTrue($"the default busy timeout is added ({outcome.BusyTimeout})", outcome.BusyTimeout == SQLiteDatabase.BusyTimeoutMilliseconds);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAConnectionStringWithNoDatabaseFile()
    {
        When.A<string[]>("builds databases from strings that name no file",
            new[] { "", "Version=3;BusyTimeout=100", "Data Source=:memory:", "Data Source=file:shared?mode=memory" },
            strings => strings.Select(Refusal).ToArray())
        .TheTest
        .ShouldPass<string?[]>((because, _, refusals) =>
        {
            because.ItsTrue($"each one is refused with an ArgumentException ({string.Join(" | ", refusals)})", refusals.All(r => r == nameof(ArgumentException)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void OpenAndReportTheFileFromFileIsGiven()
    {
        When.A<string>("builds a database from a.db and writes a row",
            () => TempDirectory(),
            directory =>
            {
                string path = Path.Combine(directory, "a.db");
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(path));
                try
                {
                    database.ExecuteSql("CREATE TABLE Item (Name TEXT)");
                    database.ExecuteSql("INSERT INTO Item (Name) VALUES ('here')");
                    SQLiteConnectionStringBuilder used = new SQLiteConnectionStringBuilder(database.ConnectionString);
                    return new FromFileOutcome(path, database.DatabaseFile.FullName, database.ConnectionName ?? string.Empty, used.DataSource, used.BusyTimeout,
                        ReadNames(path), File.Exists(Path.Combine(directory, "a.sqlite")));
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<FromFileOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"DatabaseFile is a.db, not the default database ({outcome.DatabaseFile})", outcome.DatabaseFile == outcome.Path);
            because.ItsTrue($"ConnectionName is 'a' ({outcome.ConnectionName})", outcome.ConnectionName == "a");
            because.ItsTrue($"the connection opens a.db ({outcome.DataSource})", outcome.DataSource == outcome.Path);
            because.ItsTrue($"with the shared busy timeout ({outcome.BusyTimeout})", outcome.BusyTimeout == SQLiteDatabase.BusyTimeoutMilliseconds);
            because.ItsTrue($"the row went into a.db ({string.Join(",", outcome.NamesInFile)})", outcome.NamesInFile.SequenceEqual(new[] { "here" }));
            because.ItsTrue("and no a.sqlite was made beside it", !outcome.SqliteSiblingExists);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string? Refusal(string connectionString)
    {
        try
        {
            SQLiteDatabase.FromConnectionString(connectionString);
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }

    private static string[] ReadNames(string path)
    {
        using SQLiteConnection connection = new SQLiteConnection($"Data Source={path};Version=3;");
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand("SELECT Name FROM Item ORDER BY Name", connection);
        using SQLiteDataReader reader = command.ExecuteReader();
        List<string> names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }
        return names.ToArray();
    }

    private static string TempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bam_data_tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch
        {
            // best effort cleanup
        }
    }

    private sealed record ConnectionStringOutcome(string Path, string DatabaseFile, string ConnectionName, string DataSource, int BusyTimeout, string JournalMode, string[] NamesInFile, bool SqliteSiblingExists);

    private sealed record DefaultsOutcome(string Expected, string DataSource, string DatabaseFile, int BusyTimeout);

    private sealed record FromFileOutcome(string Path, string DatabaseFile, string ConnectionName, string DataSource, int BusyTimeout, string[] NamesInFile, bool SqliteSiblingExists);
}
