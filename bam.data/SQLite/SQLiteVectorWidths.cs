namespace Bam.Data
{
    /// <summary>
    /// Renders the SQLite DDL that records and enforces each vector column's width (bam.data#6 step 3). Every vector
    /// column gets a row in <see cref="TableName"/>:
    /// <list type="bullet">
    /// <item><description><b>Fixed width</b> (<c>[VectorColumn(768)]</c>): the row holds the declared width, and the
    /// column's own <c>CHECK</c> enforces it.</description></item>
    /// <item><description><b>Open width</b> (<c>[VectorColumn]</c>): the row starts with a NULL width. A
    /// <c>BEFORE INSERT</c> and a <c>BEFORE UPDATE</c> trigger record the first non-null value's width and then refuse
    /// any value of another width, so every value in one database has one width, whoever writes it.</description></item>
    /// </list>
    /// The table is also how reverse extraction recognizes a BLOB as a vector column and recovers its width;
    /// <c>IsOpenWidth</c> keeps an open column open after its first write sets <c>Dimensions</c>.
    /// </summary>
    public static class SQLiteVectorWidths
    {
        /// <summary>
        /// The table that records each vector column's width.
        /// </summary>
        public const string TableName = "bam_vector_column";

        /// <summary>
        /// The message a trigger raises when a value's width doesn't match the column's recorded width. The column is
        /// named in the full message.
        /// </summary>
        public const string WidthMismatchMessage = "vector width mismatch";

        /// <summary>
        /// The statements that record a vector column of <paramref name="tableName"/> and, for an open width, enforce
        /// one width per database. Each statement is complete; join them with the writer's statement separator.
        /// </summary>
        /// <param name="tableName">The table holding the vector column.</param>
        /// <param name="columnName">The vector column's name.</param>
        /// <param name="dimensions">The declared width, or 0 or less for an open width.</param>
        /// <returns>The statements, in order.</returns>
        public static string[] GetStatements(string tableName, string columnName, int dimensions)
        {
            ArgumentException.ThrowIfNullOrEmpty(tableName);
            ArgumentException.ThrowIfNullOrEmpty(columnName);
            bool openWidth = dimensions <= 0;
            List<string> statements = new List<string>
            {
                $"CREATE TABLE IF NOT EXISTS {TableName} (TableName TEXT NOT NULL, ColumnName TEXT NOT NULL, Dimensions INTEGER NULL, IsOpenWidth INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (TableName, ColumnName))",
                $"INSERT OR IGNORE INTO {TableName} (TableName, ColumnName, Dimensions, IsOpenWidth) VALUES ({Literal(tableName)}, {Literal(columnName)}, {(openWidth ? "NULL, 1" : dimensions.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", 0")})"
            };
            if (openWidth)
            {
                statements.Add(Trigger(tableName, columnName, "ins", "INSERT"));
                statements.Add(Trigger(tableName, columnName, "upd", $"UPDATE OF {Identifier(columnName)}"));
            }
            return statements.ToArray();
        }

        private static string Trigger(string tableName, string columnName, string suffix, string triggerEvent)
        {
            string value = $"NEW.{Identifier(columnName)}";
            string row = $"TableName = {Literal(tableName)} AND ColumnName = {Literal(columnName)}";
            string message = Literal($"{WidthMismatchMessage}: {tableName}.{columnName} holds one width per database (see {TableName})");
            string malformed = Literal($"vector BLOB length must be a positive multiple of {VectorBlobEncoding.BytesPerComponent}: {tableName}.{columnName}");
            return $"CREATE TRIGGER IF NOT EXISTS {Identifier($"bam_vec_{tableName}_{columnName}_{suffix}")} BEFORE {triggerEvent} ON {Identifier(tableName)} WHEN {value} IS NOT NULL BEGIN "
                + $"SELECT RAISE(ABORT, {malformed}) WHERE length({value}) = 0 OR length({value}) % {VectorBlobEncoding.BytesPerComponent} <> 0; "
                + $"UPDATE {TableName} SET Dimensions = length({value}) / {VectorBlobEncoding.BytesPerComponent} WHERE {row} AND Dimensions IS NULL; "
                + $"SELECT RAISE(ABORT, {message}) WHERE length({value}) <> {VectorBlobEncoding.BytesPerComponent} * (SELECT Dimensions FROM {TableName} WHERE {row}); "
                + "END";
        }

        /// <summary>
        /// A SQL string literal, with embedded single quotes doubled.
        /// </summary>
        private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

        /// <summary>
        /// A quoted SQL identifier, with embedded double quotes doubled.
        /// </summary>
        private static string Identifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
