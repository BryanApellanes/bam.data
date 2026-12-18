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
    /// The table is also how reverse extraction recognizes a BLOB as a vector column and recovers its width.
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
        /// The statements that record <paramref name="column"/> of <paramref name="tableName"/> and, for an open width,
        /// enforce one width per database. Each statement is complete; join them with the writer's statement separator.
        /// </summary>
        /// <param name="tableName">The table holding the vector column.</param>
        /// <param name="column">The vector column.</param>
        /// <returns>The statements, in order.</returns>
        public static string[] GetStatements(string tableName, VectorColumnAttribute column)
        {
            ArgumentNullException.ThrowIfNull(column);
            List<string> statements = new List<string>
            {
                $"CREATE TABLE IF NOT EXISTS {TableName} (TableName TEXT NOT NULL, ColumnName TEXT NOT NULL, Dimensions INTEGER NULL, PRIMARY KEY (TableName, ColumnName))",
                $"INSERT OR IGNORE INTO {TableName} (TableName, ColumnName, Dimensions) VALUES ({Literal(tableName)}, {Literal(column.Name)}, {(column.IsOpenWidth ? "NULL" : column.Dimensions.ToString(System.Globalization.CultureInfo.InvariantCulture))})"
            };
            if (column.IsOpenWidth)
            {
                statements.Add(Trigger(tableName, column.Name, "ins", "INSERT"));
                statements.Add(Trigger(tableName, column.Name, "upd", $"UPDATE OF {Identifier(column.Name)}"));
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
