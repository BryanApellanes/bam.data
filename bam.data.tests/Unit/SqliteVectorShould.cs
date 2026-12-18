using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using Bam.Data.SQLite;
using Bam.Test;
using Bam.Tests;

namespace Bam.Data.Tests.Unit;

/// <summary>
/// bam.data#6: SQLite stores a vector as a little-endian float32 BLOB and ranks it with the managed
/// <c>vec_distance_cosine</c> / <c>vec_distance_l2</c> functions.
/// </summary>
[UnitTestMenu("SQLite vectors should", "sqvec")]
public class SqliteVectorShould : UnitTestMenuContainer
{
    [UnitTest]
    public void EncodeVectorsAsLittleEndianFloat32()
    {
        When.A<Vector>("encodes [1, -2.5, 0] and round-trips NaN and -0",
            new Vector(new float[] { 1f, -2.5f, 0f }),
            vector =>
            {
                byte[] blob = VectorBlobEncoding.ToBlob(vector);
                Vector odd = VectorBlobEncoding.FromBlob(VectorBlobEncoding.ToBlob(new Vector(new float[] { float.NaN, -0f, float.MaxValue })));
                return new EncodingOutcome(Convert.ToHexString(blob), odd.Values.ToArray(), Refused(new byte[3]), Refused(Array.Empty<byte>()));
            })
        .TheTest
        .ShouldPass<EncodingOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the bytes are sqlite-vec's float32 layout ({outcome.Hex})", outcome.Hex == "0000803F000020C000000000");
            because.ItsTrue("NaN survives", float.IsNaN(outcome.Odd[0]));
            because.ItsTrue("-0 keeps its sign", float.IsNegative(outcome.Odd[1]) && outcome.Odd[1] == 0f);
            because.ItsTrue("float.MaxValue survives", outcome.Odd[2] == float.MaxValue);
            because.ItsTrue("a 3-byte BLOB is refused", outcome.RefusesThreeBytes);
            because.ItsTrue("an empty BLOB is refused", outcome.RefusesEmpty);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RenderVectorColumnsAsBlobsWithAWidthCheck()
    {
        When.A<SQLiteSqlStringBuilder>("renders fixed, open and required vector columns",
            new SQLiteSqlStringBuilder(),
            builder => new DdlOutcome(
                builder.GetColumnDefinition(new VectorColumnAttribute(3) { Name = "Embedding" }),
                builder.GetColumnDefinition(new VectorColumnAttribute { Name = "Embedding" }),
                builder.GetColumnDefinition(new VectorColumnAttribute(2) { Name = "E", AllowNull = false }),
                IndexDdl(),
                Error(() => new SQLiteSqlStringBuilder().WriteCreateIndexes(typeof(GinIndexTestTableDao)))?.Contains("access-method") == true))
        .TheTest
        .ShouldPass<DdlOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"fixed width checks 4 bytes a component ({outcome.Fixed})", outcome.Fixed == "\"Embedding\" BLOB CHECK (\"Embedding\" IS NULL OR (typeof(\"Embedding\") = 'blob' AND length(\"Embedding\") = 12))");
            because.ItsTrue($"open width has no check ({outcome.Open})", outcome.Open == "\"Embedding\" BLOB");
            because.ItsTrue($"NOT NULL is kept ({outcome.Required})", outcome.Required == "\"E\" BLOB NOT NULL CHECK (\"E\" IS NULL OR (typeof(\"E\") = 'blob' AND length(\"E\") = 8))");
            because.ItsTrue($"a vector index writes nothing ({outcome.IndexDdl})", !outcome.IndexDdl.Contains("ivfflat") && !outcome.IndexDdl.Contains("Embedding"));
            because.ItsTrue("any other index with access-method options is still refused", outcome.OtherAccessMethodRefused);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void OrderNearestByTheDistanceFunctionWithNullsLast()
    {
        When.A<SQLiteSqlStringBuilder>("orders by cosine after a filter, then limits",
            new SQLiteSqlStringBuilder(),
            builder =>
            {
                builder.Select("VectorTestTable", "Id", "Label");
                builder.Where("Label", "goal");
                builder.OrderByNearest("Embedding", new Vector(new float[] { 1f, 2f, 3f }), VectorDistance.Cosine);
                builder.Limit(10);
                SQLiteSqlStringBuilder l2 = new SQLiteSqlStringBuilder();
                l2.OrderByNearest("Embedding", new Vector(new float[] { 1f }), VectorDistance.Euclidean);
                bool innerProductRefused = false;
                try
                {
                    new SQLiteSqlStringBuilder().OrderByNearest("Embedding", new Vector(new float[] { 1f }), VectorDistance.InnerProduct);
                }
                catch (NotSupportedException)
                {
                    innerProductRefused = true;
                }
                DbParameter parameter = new SQLiteParameterBuilder().BuildParameter(builder.Filters.OfType<VectorDistanceOrdering>().Single());
                string[] refusedQueries = new[]
                {
                    QueryRefusal(new float[] { float.NaN, 1f }, VectorDistance.Cosine),
                    QueryRefusal(new float[] { float.PositiveInfinity, 1f }, VectorDistance.Euclidean),
                    QueryRefusal(new float[] { 1f, float.NegativeInfinity }, VectorDistance.Cosine),
                    QueryRefusal(new float[] { 0f, 0f }, VectorDistance.Cosine)
                };
                bool zeroL2Allowed = QueryRefusal(new float[] { 0f, 0f }, VectorDistance.Euclidean) == string.Empty;
                return new OrderingOutcome(builder.ToString(), l2.ToString(), innerProductRefused, parameter.DbType, Convert.ToHexString((byte[])parameter.Value!), refusedQueries, zeroL2Allowed);
            })
        .TheTest
        .ShouldPass<OrderingOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"cosine ordering puts NULL distances last ({outcome.Sql})", outcome.Sql.Contains("ORDER BY vec_distance_cosine([Embedding], @Embedding2) NULLS LAST"));
            because.ItsTrue("the limit follows", outcome.Sql.Contains("LIMIT 10"));
            because.ItsTrue($"Euclidean uses vec_distance_l2 ({outcome.L2Sql})", outcome.L2Sql.Contains("vec_distance_l2([Embedding], @Embedding1)"));
            because.ItsTrue("inner product is refused", outcome.InnerProductRefused);
            because.ItsTrue($"the query vector binds as binary ({outcome.ParameterType})", outcome.ParameterType == DbType.Binary);
            because.ItsTrue($"in the BLOB layout ({outcome.ParameterHex})", outcome.ParameterHex == "0000803F0000004000004040");
            because.ItsTrue($"NaN, +inf, -inf and an all-zero cosine query are refused ({string.Join(" | ", outcome.RefusedQueries)})",
                outcome.RefusedQueries.All(message => message.Contains("Embedding")));
            because.ItsTrue("an all-zero L2 query is allowed (its distances are real)", outcome.ZeroL2Allowed);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ComputeCosineAndL2Distances()
    {
        When.A<string>("computes distances over encoded vectors",
            "distances",
            _ => new DistanceOutcome(
                SQLiteVectorFunctions.CosineDistance(Blob(1, 0), Blob(0, 1)),
                SQLiteVectorFunctions.CosineDistance(Blob(1, 0), Blob(2, 0)),
                SQLiteVectorFunctions.CosineDistance(Blob(1, 0), Blob(-1, 0)),
                SQLiteVectorFunctions.L2Distance(Blob(0, 0), Blob(3, 4)),
                SQLiteVectorFunctions.CosineDistance(Blob(0, 0), Blob(1, 0)),
                SQLiteVectorFunctions.CosineDistance(null, Blob(1, 0)),
                SQLiteVectorFunctions.L2Distance(Blob(1, 0), null),
                MismatchMessage()))
        .TheTest
        .ShouldPass<DistanceOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"orthogonal vectors are 1 apart ({outcome.Orthogonal})", Near(outcome.Orthogonal, 1));
            because.ItsTrue($"parallel vectors are 0 apart ({outcome.Parallel})", Near(outcome.Parallel, 0));
            because.ItsTrue($"opposite vectors are 2 apart ({outcome.Opposite})", Near(outcome.Opposite, 2));
            because.ItsTrue($"L2 of (0,0)-(3,4) is 5 ({outcome.L2})", Near(outcome.L2, 5));
            because.ItsTrue("a zero vector has no cosine distance", outcome.ZeroCosine == null);
            because.ItsTrue("NULL in gives NULL out", outcome.NullCosine == null && outcome.NullL2 == null);
            because.ItsTrue($"different widths are refused naming both ({outcome.Mismatch})", outcome.Mismatch.Contains("2 and 3"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void StoreRankAndHydrateVectorsInARealFile()
    {
        When.A<string>("writes vectors to a file, ranks them nearest first and reads them back",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "vectors.db")));
                try
                {
                    SQLiteSqlStringBuilder ddl = new SQLiteSqlStringBuilder();
                    ddl.WriteCreateTable("VectorTestTable", "\"Id\" INTEGER PRIMARY KEY, \"Label\" TEXT, " + ddl.GetColumnDefinition(new VectorColumnAttribute(3) { Name = "Embedding" }), Array.Empty<object>());
                    database.ExecuteSql(ddl.ToString());
                    Insert(database, 1, "east", new Vector(new float[] { 1f, 0f, 0f }));
                    Insert(database, 2, "north", new Vector(new float[] { 0f, 1f, 0f }));
                    Insert(database, 3, "west", new Vector(new float[] { -1f, 0f, 0f }));
                    Insert(database, 4, "none", null);
                    Insert(database, 5, "north-east", new Vector(new float[] { 1f, 1f, 0f }));
                    Insert(database, 7, "zero", new Vector(new float[] { 0f, 0f, 0f }));
                    InsertBlob(database, 8, "nan", VectorBlobEncoding.ToBlob(new Vector(new float[] { float.NaN, 1f, 0f }))); // written past the parameter builder, which refuses NaN
                    string? wrongWidth = Error(() => Insert(database, 6, "wide", new Vector(new float[] { 1f, 2f, 3f, 4f })));

                    SQLiteSqlStringBuilder query = new SQLiteSqlStringBuilder();
                    query.Select("VectorTestTable", "Id", "Label", "Embedding");
                    query.OrderByNearest("Embedding", new Vector(new float[] { 1f, 0.1f, 0f }), VectorDistance.Cosine);
                    query.Limit(10);
                    DataTable table = Read(database, query);
                    string[] order = table.Rows.Cast<DataRow>().Select(row => (string)row["Label"]).ToArray();
                    Vector? hydrated = new VectorTestTableDao(table.Rows[0]).Embedding;

                    SQLiteSqlStringBuilder narrow = new SQLiteSqlStringBuilder();
                    narrow.Select("VectorTestTable", "Id");
                    narrow.OrderByNearest("Embedding", new Vector(new float[] { 1f, 0f }), VectorDistance.Cosine);
                    string? queryWidth = Error(() => Read(database, narrow));
                    return new RealFileOutcome(order, hydrated?.Values.ToArray() ?? Array.Empty<float>(), wrongWidth ?? string.Empty, queryWidth ?? string.Empty);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<RealFileOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"rows come nearest first ({string.Join(",", outcome.Order)})",
                outcome.Order.Take(4).SequenceEqual(new[] { "east", "north-east", "north", "west" }));
            because.ItsTrue($"and the rows with no distance (no vector, a zero vector, NaN) come after every real match ({string.Join(",", outcome.Order)})",
                outcome.Order.Length == 7 && outcome.Order.Skip(4).OrderBy(label => label).SequenceEqual(new[] { "nan", "none", "zero" }));
            because.ItsTrue($"the nearest row hydrates its Vector ({string.Join(",", outcome.Hydrated)})", outcome.Hydrated.SequenceEqual(new[] { 1f, 0f, 0f }));
            because.ItsTrue($"SQLite's CHECK refuses a 4-wide vector in a 3-wide column ({outcome.WrongWidth})", outcome.WrongWidth.Contains("CHECK", StringComparison.OrdinalIgnoreCase));
            because.ItsTrue($"a 2-wide query against 3-wide rows is an error naming both widths ({outcome.QueryWidth})",
                outcome.QueryWidth.Contains("vec_distance_cosine") && outcome.QueryWidth.Contains("3 and 2"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static void Insert(SQLiteDatabase database, int id, string label, Vector? embedding)
    {
        SQLiteParameterBuilder parameters = new SQLiteParameterBuilder();
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand("INSERT INTO VectorTestTable (Id, Label, Embedding) VALUES (@Id, @Label, @Embedding)", connection);
        command.Parameters.Add(parameters.BuildParameter("Id", id));
        command.Parameters.Add(parameters.BuildParameter("Label", label));
        command.Parameters.Add(embedding == null ? new SQLiteParameter("@Embedding", DBNull.Value) : parameters.BuildParameter("Embedding", embedding));
        command.ExecuteNonQuery();
    }

    private static void InsertBlob(SQLiteDatabase database, int id, string label, byte[] blob)
    {
        using SQLiteConnection connection = new SQLiteConnection(database.ConnectionString);
        connection.Open();
        using SQLiteCommand command = new SQLiteCommand("INSERT INTO VectorTestTable (Id, Label, Embedding) VALUES (@Id, @Label, @Embedding)", connection);
        command.Parameters.Add(new SQLiteParameter("@Id", id));
        command.Parameters.Add(new SQLiteParameter("@Label", label));
        command.Parameters.Add(new SQLiteParameter("@Embedding", DbType.Binary) { Value = blob });
        command.ExecuteNonQuery();
    }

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

    private static string QueryRefusal(float[] components, VectorDistance distance)
    {
        try
        {
            new SQLiteSqlStringBuilder().OrderByNearest("Embedding", new Vector(components), distance);
            return string.Empty;
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    private static string IndexDdl()
    {
        SQLiteSqlStringBuilder builder = new SQLiteSqlStringBuilder();
        builder.WriteCreateIndexes(typeof(VectorTestTableDao));
        return builder.ToString();
    }

    private static bool Refused(byte[] blob)
    {
        try
        {
            VectorBlobEncoding.FromBlob(blob);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static string MismatchMessage()
    {
        return Error(() => SQLiteVectorFunctions.CosineDistance(Blob(1, 0), Blob(1, 0, 0))) ?? string.Empty;
    }

    private static byte[] Blob(params float[] components) => VectorBlobEncoding.ToBlob(new Vector(components));

    private static bool Near(double? value, double expected) => value.HasValue && Math.Abs(value.Value - expected) < 1e-6;

    private static string TempDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam-sqvec-" + Guid.NewGuid().ToString("N"));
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

    private sealed record EncodingOutcome(string Hex, float[] Odd, bool RefusesThreeBytes, bool RefusesEmpty);
    private sealed record DdlOutcome(string Fixed, string Open, string Required, string IndexDdl, bool OtherAccessMethodRefused);

    /// <summary>
    /// A table with a non-vector index that declares an access method, which SQLite must still refuse.
    /// </summary>
    [Table("GinIndexTestTable", "VectorTest")]
    private sealed class GinIndexTestTableDao : Bam.Data.Dao
    {
        [Column(Name = "Tags", DbDataType = "TEXT", AllowNull = true)]
        [Index(AccessMethod = "gin")]
        public string? Tags
        {
            get => GetStringValue("Tags");
            set => SetValue("Tags", value!);
        }

        public override IQueryFilter GetUniqueFilter()
        {
            QueryFilter filter = new QueryFilter("Tags") == (Tags ?? string.Empty);
            return filter;
        }
    }
    private sealed record OrderingOutcome(string Sql, string L2Sql, bool InnerProductRefused, DbType ParameterType, string ParameterHex, string[] RefusedQueries, bool ZeroL2Allowed);
    private sealed record DistanceOutcome(double? Orthogonal, double? Parallel, double? Opposite, double? L2, double? ZeroCosine, double? NullCosine, double? NullL2, string Mismatch);
    private sealed record RealFileOutcome(string[] Order, float[] Hydrated, string WrongWidth, string QueryWidth);
}
