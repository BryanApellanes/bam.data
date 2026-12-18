using System.Data;
using System.Data.SQLite;
using Bam.Data.SQLite;
using Bam.Test;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#6 step 3: SQLite records every vector column's width in <c>bam_vector_column</c>, enforces one width per
/// database for an open-width column, and refuses non-finite components on write.
/// </summary>
[UnitTestMenu("SQLite vector widths should", "sqvecw")]
public class SqliteVectorWidthsShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RecordFixedAndOpenWidthsInTheirOwnTable()
    {
        When.A<string>("creates a table with a fixed and an open vector column",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "widths.db")));
                try
                {
                    string ddl = CreateTable(database);
                    return new RecordOutcome(ddl, Widths(database), Triggers(database));
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<RecordOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the fixed column records 3 ({string.Join(";", outcome.Widths)})", outcome.Widths.Contains("WidthTestTable.Fixed=3"));
            because.ItsTrue($"the open column records no width yet ({string.Join(";", outcome.Widths)})", outcome.Widths.Contains("WidthTestTable.Open=null/open"));
            because.ItsTrue($"a generated fixed column ([Column(DbDataType=\"vector\", MaxLength=\"3\")]) records 3 ({string.Join(";", outcome.Widths)})", outcome.Widths.Contains("WidthTestTable.GenFixed=3"));
            because.ItsTrue($"a generated open column (no MaxLength) records no width yet ({string.Join(";", outcome.Widths)})", outcome.Widths.Contains("WidthTestTable.GenOpen=null/open"));
            because.ItsTrue($"only the open columns have insert and update triggers ({string.Join(",", outcome.Triggers)})",
                outcome.Triggers.SequenceEqual(new[] { "bam_vec_WidthTestTable_GenOpen_ins", "bam_vec_WidthTestTable_GenOpen_upd", "bam_vec_WidthTestTable_Open_ins", "bam_vec_WidthTestTable_Open_upd" }));
            because.ItsTrue("the fixed columns have no trigger, their CHECK enforces them", !outcome.Ddl.Contains("bam_vec_WidthTestTable_Fixed") && !outcome.Ddl.Contains("bam_vec_WidthTestTable_GenFixed"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void HoldAnOpenWidthColumnToItsFirstWidth()
    {
        When.A<string>("writes 3-wide vectors to an open column, then a 4-wide insert, a 4-wide update and a raw 6-byte BLOB",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "open.db")));
                try
                {
                    CreateTable(database);
                    string? malformedFirst = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (1, @v)", Blob(new byte[6])));
                    string widthAfterMalformed = Widths(database).Single(w => w.StartsWith("WidthTestTable.Open="));
                    Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (2, @v)", Vector(1f, 0f, 0f));
                    Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (3, @v)", Vector(0f, 1f, 0f));
                    Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (4, NULL)");
                    string? wideInsert = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (5, @v)", Vector(1f, 2f, 3f, 4f)));
                    string? wideUpdate = Error(() => Execute(database, "UPDATE WidthTestTable SET Open = @v WHERE Id = 2", Vector(1f, 2f, 3f, 4f)));
                    string? sameWidthUpdate = Error(() => Execute(database, "UPDATE WidthTestTable SET Open = @v WHERE Id = 4", Vector(0f, 0f, 1f)));

                    SQLiteSqlStringBuilder query = new SQLiteSqlStringBuilder();
                    query.Select("WidthTestTable", "Id");
                    query.OrderByNearest("Open", new Vector(new float[] { 0f, 1f, 0.1f }), VectorDistance.Cosine);
                    string[] order = Read(database, query).Rows.Cast<DataRow>().Select(row => Convert.ToString(row["Id"])!).ToArray();
                    return new OpenOutcome(malformedFirst ?? string.Empty, widthAfterMalformed, Widths(database).Single(w => w.StartsWith("WidthTestTable.Open=")),
                        wideInsert ?? string.Empty, wideUpdate ?? string.Empty, sameWidthUpdate, order);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<OpenOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a malformed first BLOB is refused ({outcome.MalformedFirst})", outcome.MalformedFirst.Contains("multiple of 4"));
            because.ItsTrue($"and records nothing ({outcome.WidthAfterMalformed})", outcome.WidthAfterMalformed == "WidthTestTable.Open=null/open");
            because.ItsTrue($"the first vector sets the width to 3 ({outcome.Width})", outcome.Width == "WidthTestTable.Open=3/open");
            because.ItsTrue($"a 4-wide insert is refused naming the column ({outcome.WideInsert})", outcome.WideInsert.Contains("vector width mismatch") && outcome.WideInsert.Contains("WidthTestTable.Open"));
            because.ItsTrue($"a 4-wide update is refused ({outcome.WideUpdate})", outcome.WideUpdate.Contains("vector width mismatch"));
            because.ItsTrue($"a 3-wide update is allowed ({outcome.SameWidthUpdate ?? "ok"})", outcome.SameWidthUpdate == null);
            because.ItsTrue($"and ranking works over the open column ({string.Join(",", outcome.Order)})", outcome.Order.Take(3).SequenceEqual(new[] { "3", "4", "2" }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseNonFiniteComponentsOnWrite()
    {
        When.A<string>("binds NaN, +inf and a finite vector",
            "non-finite",
            _ =>
            {
                SQLiteParameterBuilder builder = new SQLiteParameterBuilder();
                return new NonFiniteOutcome(
                    Error(() => builder.BuildParameter("Embedding", new Vector(new float[] { float.NaN, 1f })))?.Contains("finite") == true,
                    Error(() => builder.BuildParameter("Embedding", new Vector(new float[] { 1f, float.PositiveInfinity })))?.Contains("finite") == true,
                    Error(() => builder.BuildParameter("Embedding", new Vector(new float[] { 1f, 2f }))) == null);
            })
        .TheTest
        .ShouldPass<NonFiniteOutcome>((because, _, outcome) =>
        {
            because.ItsTrue("NaN is refused", outcome.NaNRefused);
            because.ItsTrue("infinity is refused", outcome.InfinityRefused);
            because.ItsTrue("a finite vector binds", outcome.FiniteBinds);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string CreateTable(SQLiteDatabase database)
    {
        SQLiteSqlStringBuilder ddl = new SQLiteSqlStringBuilder();
        ddl.WriteSchemaScript(typeof(WidthTestTableDao));
        string sql = ddl.ToString();
        database.ExecuteSql(sql);
        return sql;
    }

    private static string[] Widths(SQLiteDatabase database)
    {
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand($"SELECT TableName, ColumnName, Dimensions, IsOpenWidth FROM {SQLiteVectorWidths.TableName} ORDER BY ColumnName", connection);
        using SQLiteDataReader reader = command.ExecuteReader();
        List<string> widths = new List<string>();
        while (reader.Read())
        {
            widths.Add($"{reader.GetString(0)}.{reader.GetString(1)}={(reader.IsDBNull(2) ? "null" : reader.GetInt64(2).ToString())}{(reader.GetInt64(3) == 1 ? "/open" : "")}");
        }
        return widths.ToArray();
    }

    private static string[] Triggers(SQLiteDatabase database)
    {
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand("SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name", connection);
        using SQLiteDataReader reader = command.ExecuteReader();
        List<string> names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }
        return names.ToArray();
    }

    private static void Execute(SQLiteDatabase database, string sql, SQLiteParameter? value = null)
    {
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand(sql, connection);
        if (value != null)
        {
            command.Parameters.Add(value);
        }
        command.ExecuteNonQuery();
    }

    private static SQLiteParameter Vector(params float[] components) => (SQLiteParameter)new SQLiteParameterBuilder().BuildParameter("v", new Vector(components));

    private static SQLiteParameter Blob(byte[] blob) => new SQLiteParameter("@v", DbType.Binary) { Value = blob };

    private static DataTable Read(SQLiteDatabase database, SQLiteSqlStringBuilder query)
    {
        SQLiteParameterBuilder parameters = new SQLiteParameterBuilder();
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand(query.ToString(), connection);
        foreach (IParameterInfo filter in query.Filters)
        {
            command.Parameters.Add(parameters.BuildParameter(filter));
        }
        DataTable table = new DataTable();
        using (SQLiteDataReader reader = command.ExecuteReader())
        {
            table.Load(reader);
        }
        return table;
    }

    private static string? Error(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string TempDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam-sqvecw-" + Guid.NewGuid().ToString("N"));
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

    private sealed record RecordOutcome(string Ddl, string[] Widths, string[] Triggers);
    private sealed record OpenOutcome(string MalformedFirst, string WidthAfterMalformed, string Width, string WideInsert, string WideUpdate, string? SameWidthUpdate, string[] Order);
    private sealed record NonFiniteOutcome(bool NaNRefused, bool InfinityRefused, bool FiniteBinds);

    /// <summary>
    /// A table with a fixed-width and an open-width vector column declared each way: <see cref="VectorColumnAttribute"/>,
    /// and the <c>[Column(DbDataType="vector")]</c> shape schema codegen emits.
    /// </summary>
    [Table("WidthTestTable", "VectorWidths")]
    private sealed class WidthTestTableDao : Bam.Data.Dao
    {
        [KeyColumn(Name = "Id", DbDataType = "BigInt", MaxLength = "19")]
        public ulong? Id
        {
            get => GetULongValue("Id");
            set => SetValue("Id", value!);
        }

        [VectorColumn(3, Name = "Fixed")]
        public Vector? Fixed
        {
            get => GetVectorValue("Fixed");
            set => SetValue("Fixed", value!);
        }

        [VectorColumn(Name = "Open")]
        public Vector? Open
        {
            get => GetVectorValue("Open");
            set => SetValue("Open", value!);
        }

        [Column(Name = "GenFixed", DbDataType = "vector", MaxLength = "3", AllowNull = true)]
        public Vector? GenFixed
        {
            get => GetVectorValue("GenFixed");
            set => SetValue("GenFixed", value!);
        }

        [Column(Name = "GenOpen", DbDataType = "vector", AllowNull = true)]
        public Vector? GenOpen
        {
            get => GetVectorValue("GenOpen");
            set => SetValue("GenOpen", value!);
        }

        public override IQueryFilter GetUniqueFilter()
        {
            QueryFilter filter = new QueryFilter("Id") == (Id ?? 0);
            return filter;
        }
    }
}
