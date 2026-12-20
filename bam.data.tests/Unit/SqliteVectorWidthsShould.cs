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
                outcome.Triggers.SequenceEqual(new[] { "bam_vec_14_WidthTestTable_GenOpen_ains", "bam_vec_14_WidthTestTable_GenOpen_aupd", "bam_vec_14_WidthTestTable_GenOpen_ins", "bam_vec_14_WidthTestTable_GenOpen_upd", "bam_vec_14_WidthTestTable_Open_ains", "bam_vec_14_WidthTestTable_Open_aupd", "bam_vec_14_WidthTestTable_Open_ins", "bam_vec_14_WidthTestTable_Open_upd" }));
            because.ItsTrue("the fixed columns have no trigger, their CHECK enforces them", !outcome.Ddl.Contains("WidthTestTable_Fixed_") && !outcome.Ddl.Contains("WidthTestTable_GenFixed_"));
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

    [UnitTest]
    public void StartAgainAfterADropOrADeletedRow()
    {
        When.A<string>("records 3, drops and re-creates the table through the schema writer, then deletes the row",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "reset.db")));
                try
                {
                    CreateTable(database);
                    Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (1, @v)", Vector(1f, 0f, 0f));
                    SQLiteSqlStringBuilder drop = new SQLiteSqlStringBuilder();
                    drop.WriteDropTable("WidthTestTable");
                    database.ExecuteSchemaScript(drop, new SQLiteParameterBuilder());
                    string afterDrop = Width(database, "Open");
                    CreateTable(database);
                    string? fourAfterDrop = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (2, @v)", Vector(1f, 2f, 3f, 4f)));
                    string afterReinsert = Width(database, "Open");

                    Execute(database, "UPDATE WidthTestTable SET Open = NULL");
                    Execute(database, $"DELETE FROM {SQLiteVectorWidths.TableName} WHERE ColumnName = 'Open'");
                    string? fiveAfterDelete = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (3, @v)", Vector(1f, 2f, 3f, 4f, 5f)));
                    string afterDelete = Width(database, "Open");
                    string? threeAfterDelete = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (4, @v)", Vector(1f, 2f, 3f)));

                    // the row is deleted again while 5-wide values remain: the next write restores it at 5
                    Execute(database, $"DELETE FROM {SQLiteVectorWidths.TableName} WHERE ColumnName = 'Open'");
                    string? keptFour = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (5, @v)", Vector(1f, 2f, 3f, 4f)));
                    string? keptFive = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (6, @v)", Vector(1f, 2f, 3f, 4f, 5f)));
                    return new ResetOutcome(afterDrop, fourAfterDrop, afterReinsert, fiveAfterDelete, afterDelete, threeAfterDelete ?? string.Empty, keptFour ?? string.Empty, keptFive);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<ResetOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"dropping the table clears its rows ({outcome.AfterDrop})", outcome.AfterDrop == "none");
            because.ItsTrue($"the re-created table takes a new width ({outcome.FourAfterDrop ?? "ok"}, {outcome.AfterReinsert})", outcome.FourAfterDrop == null && outcome.AfterReinsert == "4/open");
            because.ItsTrue($"a deleted row comes back with the next write's width ({outcome.FiveAfterDelete ?? "ok"}, {outcome.AfterDelete})", outcome.FiveAfterDelete == null && outcome.AfterDelete == "5/open");
            because.ItsTrue($"and is enforced again ({outcome.ThreeAfterDelete})", outcome.ThreeAfterDelete.Contains("vector width mismatch"));
            because.ItsTrue($"a row deleted while values remain comes back with their width: 4 refused ({outcome.KeptFour})", outcome.KeptFour.Contains("vector width mismatch"));
            because.ItsTrue($"and 5 accepted ({outcome.KeptFive ?? "ok"})", outcome.KeptFive == null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AddVectorColumnsThroughTheSchemaScriptTwice()
    {
        When.A<string>("adds an open and a fixed vector column to an existing table, running the script twice",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "add.db")));
                try
                {
                    database.ExecuteSql("CREATE TABLE AddTable (Id INTEGER PRIMARY KEY)");
                    for (int run = 0; run < 2; run++)
                    {
                        SQLiteSqlStringBuilder add = new SQLiteSqlStringBuilder();
                        add.WriteAddColumn("AddTable", new VectorColumnAttribute { Name = "Open" });
                        add.WriteAddColumn("AddTable", new VectorColumnAttribute(2) { Name = "Fixed" });
                        database.ExecuteSchemaScript(add, new SQLiteParameterBuilder());
                    }
                    Execute(database, "INSERT INTO AddTable (Id, Open) VALUES (1, @v)", Vector(1f, 0f, 0f));
                    string? second = Error(() => Execute(database, "INSERT INTO AddTable (Id, Open) VALUES (2, @v)", Vector(1f, 0f)));
                    string? wrongFixed = Error(() => Execute(database, "INSERT INTO AddTable (Id, Fixed) VALUES (3, @v)", Vector(1f, 0f, 0f)));
                    return new AddOutcome(Widths(database), Triggers(database), second ?? string.Empty, wrongFixed ?? string.Empty);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<AddOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"both columns are recorded ({string.Join(";", outcome.Widths)})", outcome.Widths.SequenceEqual(new[] { "AddTable.Fixed=2", "AddTable.Open=3/open" }));
            because.ItsTrue($"the open column has its four triggers ({string.Join(",", outcome.Triggers)})", outcome.Triggers.Length == 4 && outcome.Triggers.All(t => t.StartsWith("bam_vec_8_AddTable_Open_")));
            because.ItsTrue($"a second width is refused ({outcome.SecondWidth})", outcome.SecondWidth.Contains("vector width mismatch"));
            because.ItsTrue($"the fixed column's CHECK holds ({outcome.WrongFixed})", outcome.WrongFixed.Contains("CHECK", StringComparison.OrdinalIgnoreCase) || outcome.WrongFixed.Contains("constraint", StringComparison.OrdinalIgnoreCase));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseNonBlobsAndRecordOnlyStoredRows()
    {
        When.A<string>("writes text and integers to vector columns, and a skipped duplicate before the first stored vector",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "types.db")));
                try
                {
                    CreateTable(database);
                    string? openText = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (1, 'abcdefghijkl')"));
                    string? fixedInteger = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Fixed) VALUES (2, 123456789012)"));
                    string? fixedText = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Fixed) VALUES (3, 'abcdefghijkl')"));
                    Execute(database, "INSERT INTO WidthTestTable (Id) VALUES (4)");
                    Execute(database, "INSERT OR IGNORE INTO WidthTestTable (Id, Open) VALUES (4, @v)", Vector(1f, 2f, 3f, 4f));
                    string afterSkipped = Width(database, "Open");
                    string? three = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (5, @v)", Vector(1f, 0f, 0f)));
                    return new TypeOutcome(openText ?? string.Empty, fixedInteger ?? string.Empty, fixedText ?? string.Empty, afterSkipped, three, Width(database, "Open"));
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<TypeOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"text in an open column is refused ({outcome.OpenText})", outcome.OpenText.Contains("non-empty BLOBs"));
            because.ItsTrue($"an integer in a fixed column is refused ({outcome.FixedInteger})", outcome.FixedInteger.Contains("constraint", StringComparison.OrdinalIgnoreCase));
            because.ItsTrue($"text in a fixed column is refused ({outcome.FixedText})", outcome.FixedText.Contains("constraint", StringComparison.OrdinalIgnoreCase));
            because.ItsTrue($"a skipped duplicate records nothing ({outcome.AfterSkipped})", outcome.AfterSkipped == "null/open");
            because.ItsTrue($"so the first stored vector sets the width ({outcome.Three ?? "ok"}, {outcome.Width})", outcome.Three == null && outcome.Width == "3/open");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SeedFromStoredRowsAndKeepTriggerNamesApart()
    {
        When.A<string>("records an open column that already holds 3-wide rows, and tables A_B.C and A.B_C",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "seed.db")));
                try
                {
                    database.ExecuteSql("CREATE TABLE Legacy (Id INTEGER PRIMARY KEY, Open BLOB)");
                    Execute(database, "INSERT INTO Legacy (Id, Open) VALUES (1, @v)", Vector(1f, 0f, 0f));
                    Run(database, SQLiteVectorWidths.GetStatements("Legacy", "Open", 0));
                    string? legacyFour = Error(() => Execute(database, "INSERT INTO Legacy (Id, Open) VALUES (2, @v)", Vector(1f, 2f, 3f, 4f)));

                    database.ExecuteSql("CREATE TABLE A_B (Id INTEGER PRIMARY KEY, C BLOB)");
                    database.ExecuteSql("CREATE TABLE A (Id INTEGER PRIMARY KEY, B_C BLOB)");
                    Run(database, SQLiteVectorWidths.GetStatements("A_B", "C", 0));
                    Run(database, SQLiteVectorWidths.GetStatements("A", "B_C", 0));
                    Execute(database, "INSERT INTO A (Id, B_C) VALUES (1, @v)", Vector(1f, 0f, 0f));
                    string? collidingFour = Error(() => Execute(database, "INSERT INTO A (Id, B_C) VALUES (2, @v)", Vector(1f, 2f, 3f, 4f)));
                    return new SeedOutcome(Width(database, "Open"), legacyFour ?? string.Empty, Triggers(database).Length, collidingFour ?? string.Empty);
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<SeedOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the stored rows' width is recorded ({outcome.LegacyWidth})", outcome.LegacyWidth == "3/open");
            because.ItsTrue($"and another width is refused ({outcome.LegacyFour})", outcome.LegacyFour.Contains("vector width mismatch"));
            because.ItsTrue($"every column gets its own four triggers ({outcome.TriggerCount})", outcome.TriggerCount == 12);
            because.ItsTrue($"A.B_C enforces its width ({outcome.CollidingFour})", outcome.CollidingFour.Contains("vector width mismatch"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void HoldTheWidthUnderEveryConflictClause()
    {
        When.A<string>("records 3, then writes 4-wide and 3-wide vectors with REPLACE, OR ABORT/FAIL/ROLLBACK and upserts",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "conflict.db")));
                try
                {
                    CreateTable(database);
                    Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (1, @v)", Vector(1f, 0f, 0f));
                    string[] fourWide = new[]
                    {
                        "INSERT OR REPLACE INTO WidthTestTable (Id, Open) VALUES (2, @v)",
                        "REPLACE INTO WidthTestTable (Id, Open) VALUES (1, @v)",
                        "UPDATE OR REPLACE WidthTestTable SET Open = @v WHERE Id = 1",
                        "INSERT INTO WidthTestTable (Id, Open) VALUES (1, @v) ON CONFLICT(Id) DO UPDATE SET Open = excluded.Open"
                    };
                    string[] refused = fourWide.Select(sql => $"{sql.Split(' ')[0]} {sql.Split(' ')[1]}: {Error(() => Execute(database, sql, Vector(1f, 2f, 3f, 4f))) ?? "accepted"}").ToArray();
                    string[] threeWide = new[]
                    {
                        "INSERT OR ABORT INTO WidthTestTable (Id, Open) VALUES (3, @v)",
                        "INSERT OR FAIL INTO WidthTestTable (Id, Open) VALUES (4, @v)",
                        "INSERT OR ROLLBACK INTO WidthTestTable (Id, Open) VALUES (5, @v)",
                        "INSERT OR REPLACE INTO WidthTestTable (Id, Open) VALUES (6, @v)",
                        "UPDATE OR ABORT WidthTestTable SET Open = @v WHERE Id = 1",
                        "INSERT INTO WidthTestTable (Id, Open) VALUES (1, @v) ON CONFLICT(Id) DO UPDATE SET Open = excluded.Open"
                    };
                    string[] accepted = threeWide.Select(sql => $"{sql.Split(' ')[0]} {sql.Split(' ')[1]}: {Error(() => Execute(database, sql, Vector(0f, 1f, 0f))) ?? "accepted"}").ToArray();
                    return new ConflictOutcome(refused, accepted, Width(database, "Open"));
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<ConflictOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"every 4-wide form is refused ({string.Join(" | ", outcome.RefusedFour)})", outcome.RefusedFour.All(r => r.Contains("vector width mismatch")));
            because.ItsTrue($"every 3-wide form is accepted ({string.Join(" | ", outcome.AcceptedThree)})", outcome.AcceptedThree.All(r => r.EndsWith(": accepted")));
            because.ItsTrue($"and the width is still 3 ({outcome.Width})", outcome.Width == "3/open");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RecordVectorColumnsAddedToAPopulatedTable()
    {
        When.A<string>("ensures the schema over a populated table that lacks its vector columns, as TryEnsureSchema does",
            () => TempDirectory(),
            directory =>
            {
                SQLiteDatabase database = SQLiteDatabase.FromFile(new FileInfo(Path.Combine(directory, "populated.db")));
                try
                {
                    database.ExecuteSql("CREATE TABLE WidthTestTable (Id INTEGER PRIMARY KEY)");
                    database.ExecuteSql("INSERT INTO WidthTestTable (Id) VALUES (1)");
                    SQLiteSqlStringBuilder schema = new SQLiteSqlStringBuilder();
                    schema.ExistingColumns = table => database.GetTableColumnNames(schema.TableNameFormatter(table));
                    schema.WriteSchemaScript(typeof(WidthTestTableDao));
                    // The script's CREATE TABLE fails tolerantly because the table exists; a width statement run before its
                    // column exists would fail with "no such column" instead.
                    List<string> failures = new List<string>();
                    database.CommandException += (_, args) => failures.Add(((DatabaseExecutionEventArgs)args).Message ?? string.Empty);
                    database.ExecuteSchemaScript(schema, new SQLiteParameterBuilder());
                    string[] widths = Widths(database);
                    string? three = Error(() => Execute(database, "INSERT INTO WidthTestTable (Id, Open) VALUES (2, @v)", Vector(1f, 0f, 0f)));
                    return new PopulatedOutcome(widths, three, Width(database, "Open"), failures.ToArray());
                }
                finally
                {
                    SQLiteConnection.ClearAllPools();
                    TryDelete(directory);
                }
            })
        .TheTest
        .ShouldPass<PopulatedOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"each added column is recorded from its declaration, not its name ({string.Join(";", outcome.Widths)})",
                outcome.Widths.SequenceEqual(new[] { "WidthTestTable.Fixed=3", "WidthTestTable.GenFixed=3", "WidthTestTable.GenOpen=null/open", "WidthTestTable.Open=null/open" }));
            because.ItsTrue($"so a 3-wide write is accepted ({outcome.Three ?? "ok"}) and sets the width ({outcome.Width})", outcome.Three == null && outcome.Width == "3/open");
            because.ItsTrue($"and no width statement ran before its column existed; the only failures are for objects that exist ({string.Join(" | ", outcome.Failures)})",
                outcome.Failures.All(failure => failure.Contains("already exists", StringComparison.OrdinalIgnoreCase)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAnUnreadableGeneratedWidth()
    {
        When.A<string>("renders generated vector columns with MaxLength \"abc\", \" 3\" and \"0\"",
            "unreadable",
            _ => new[] { "abc", " 3", "0" }
                .Select(maxLength => Error(() => new SQLiteSqlStringBuilder().GetColumnDefinition(new ColumnAttribute { Name = "E", DbDataType = "vector", MaxLength = maxLength })) ?? "rendered")
                .ToArray())
        .TheTest
        .ShouldPass<string[]>((because, _, errors) =>
        {
            because.ItsTrue($"each is refused, naming the column ({string.Join(" | ", errors)})", errors.All(e => e.Contains("Vector column E has MaxLength")));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static void Run(SQLiteDatabase database, string[] statements)
    {
        foreach (string statement in statements)
        {
            database.ExecuteSql(statement);
        }
    }

    private static string Width(SQLiteDatabase database, string columnName)
    {
        string? width = Widths(database).Select(w => w.Substring(w.IndexOf('.') + 1)).FirstOrDefault(w => w.StartsWith(columnName + "="));
        return width == null ? "none" : width.Substring(columnName.Length + 1);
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
    private sealed record ResetOutcome(string AfterDrop, string? FourAfterDrop, string AfterReinsert, string? FiveAfterDelete, string AfterDelete, string ThreeAfterDelete, string KeptFour, string? KeptFive);
    private sealed record ConflictOutcome(string[] RefusedFour, string[] AcceptedThree, string Width);
    private sealed record PopulatedOutcome(string[] Widths, string? Three, string Width, string[] Failures);
    private sealed record AddOutcome(string[] Widths, string[] Triggers, string SecondWidth, string WrongFixed);
    private sealed record TypeOutcome(string OpenText, string FixedInteger, string FixedText, string AfterSkipped, string? Three, string Width);
    private sealed record SeedOutcome(string LegacyWidth, string LegacyFour, int TriggerCount, string CollidingFour);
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
