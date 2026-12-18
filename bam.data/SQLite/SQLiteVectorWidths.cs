using System.Globalization;

namespace Bam.Data
{
    /// <summary>
    /// Renders the SQLite DDL that records and enforces each vector column's width (bam.data#6 step 3). Every vector
    /// column gets a row in <see cref="TableName"/>:
    /// <list type="bullet">
    /// <item><description><b>Fixed width</b> (<c>[VectorColumn(768)]</c>): the row holds the declared width with
    /// <c>IsOpenWidth</c> 0, and the column's own <c>CHECK</c> enforces it.</description></item>
    /// <item><description><b>Open width</b> (<c>[VectorColumn]</c>): the row holds <c>IsOpenWidth</c> 1 and the width
    /// of the values already stored, or NULL when there are none. Each column gets four triggers. The two
    /// <c>BEFORE INSERT</c>/<c>BEFORE UPDATE</c> triggers restore the column's row if it's missing, refuse a value that
    /// isn't a non-empty BLOB of whole float32 components, and refuse a value of any other width than the recorded one.
    /// The two <c>AFTER</c> triggers record the first stored value's width. Recording after the write means a row that
    /// is skipped (<c>INSERT OR IGNORE</c> on a duplicate key) records nothing.</description></item>
    /// </list>
    /// <para>
    /// <b>Resetting an open width:</b> delete the column's row (or set its <c>Dimensions</c> to NULL) once the
    /// column's values are cleared. The next write restores the row and records its own width. A row deleted while
    /// values remain comes back with their width. Dropping the table
    /// through <see cref="GetDropStatements"/> clears its rows.
    /// </para>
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
        /// The statement that creates <see cref="TableName"/> when it doesn't exist.
        /// </summary>
        public const string CreateTableStatement = "CREATE TABLE IF NOT EXISTS " + TableName + " (TableName TEXT NOT NULL, ColumnName TEXT NOT NULL, Dimensions INTEGER NULL, IsOpenWidth INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (TableName, ColumnName))";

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
            // an open column created before this table existed (bam.data#110) takes the width its rows already hold
            string recorded = openWidth
                ? $"{StoredWidth(tableName, columnName)}, 1"
                : dimensions.ToString(CultureInfo.InvariantCulture) + ", 0";
            // NOT EXISTS rather than OR IGNORE: the values (and the seed's scan) aren't evaluated once the row exists
            List<string> statements = new List<string>
            {
                CreateTableStatement,
                $"INSERT INTO {TableName} (TableName, ColumnName, Dimensions, IsOpenWidth) SELECT {Literal(tableName)}, {Literal(columnName)}, {recorded} WHERE NOT EXISTS (SELECT 1 FROM {TableName} WHERE {Row(tableName, columnName)})"
            };
            if (openWidth)
            {
                string update = $"UPDATE OF {Identifier(columnName)}";
                statements.Add(CheckTrigger(tableName, columnName, "ins", "INSERT"));
                statements.Add(CheckTrigger(tableName, columnName, "upd", update));
                statements.Add(RecordTrigger(tableName, columnName, "ains", "INSERT"));
                statements.Add(RecordTrigger(tableName, columnName, "aupd", update));
            }
            return statements.ToArray();
        }

        /// <summary>
        /// The statements that clear <paramref name="tableName"/>'s rows from <see cref="TableName"/>, written with
        /// a <c>DROP TABLE</c> so a re-created table starts with no recorded width.
        /// </summary>
        /// <param name="tableName">The table being dropped.</param>
        /// <returns>The statements, in order.</returns>
        public static string[] GetDropStatements(string tableName)
        {
            ArgumentException.ThrowIfNullOrEmpty(tableName);
            return new[]
            {
                CreateTableStatement,
                $"DELETE FROM {TableName} WHERE TableName = {Literal(tableName)}"
            };
        }

        /// <summary>
        /// The name of a vector trigger. The table name's length leads, so table <c>A_B</c> column <c>C</c> and table
        /// <c>A</c> column <c>B_C</c> get different names.
        /// </summary>
        public static string TriggerName(string tableName, string columnName, string suffix)
        {
            return $"bam_vec_{tableName.Length.ToString(CultureInfo.InvariantCulture)}_{tableName}_{columnName}_{suffix}";
        }

        private static string CheckTrigger(string tableName, string columnName, string suffix, string triggerEvent)
        {
            string value = $"NEW.{Identifier(columnName)}";
            string message = Literal($"{WidthMismatchMessage}: {tableName}.{columnName} holds one width per database (see {TableName})");
            string malformed = Literal($"vector values must be non-empty BLOBs whose length is a multiple of {VectorBlobEncoding.BytesPerComponent}: {tableName}.{columnName}");
            return $"CREATE TRIGGER IF NOT EXISTS {Identifier(TriggerName(tableName, columnName, suffix))} BEFORE {triggerEvent} ON {Identifier(tableName)} WHEN {value} IS NOT NULL BEGIN "
                // restore a deleted row without a conflict: the writer's own conflict clause (OR REPLACE, OR ABORT)
                // would otherwise apply to this insert, replacing the recorded width or refusing a correct write
                + $"INSERT INTO {TableName} (TableName, ColumnName, Dimensions, IsOpenWidth) SELECT {Literal(tableName)}, {Literal(columnName)}, {StoredWidth(tableName, columnName)}, 1 WHERE NOT EXISTS (SELECT 1 FROM {TableName} WHERE {Row(tableName, columnName)}); "
                + $"SELECT RAISE(ABORT, {malformed}) WHERE typeof({value}) <> 'blob' OR length({value}) = 0 OR length({value}) % {VectorBlobEncoding.BytesPerComponent} <> 0; "
                + $"SELECT RAISE(ABORT, {message}) WHERE length({value}) <> {VectorBlobEncoding.BytesPerComponent} * (SELECT Dimensions FROM {TableName} WHERE {Row(tableName, columnName)}); "
                + "END";
        }

        private static string RecordTrigger(string tableName, string columnName, string suffix, string triggerEvent)
        {
            string value = $"NEW.{Identifier(columnName)}";
            return $"CREATE TRIGGER IF NOT EXISTS {Identifier(TriggerName(tableName, columnName, suffix))} AFTER {triggerEvent} ON {Identifier(tableName)} WHEN {value} IS NOT NULL BEGIN "
                + $"UPDATE {TableName} SET Dimensions = length({value}) / {VectorBlobEncoding.BytesPerComponent} WHERE {Row(tableName, columnName)} AND Dimensions IS NULL; "
                + "END";
        }

        /// <summary>
        /// A subquery for the width of the column's first stored vector, or NULL when it holds none. The column is
        /// qualified by its table, so a column that doesn't exist yet is an error rather than SQLite's fallback of reading
        /// a double-quoted name as a string. Only values the triggers would accept count.
        /// </summary>
        private static string StoredWidth(string tableName, string columnName)
        {
            string column = $"{Identifier(tableName)}.{Identifier(columnName)}";
            return $"(SELECT length({column}) / {VectorBlobEncoding.BytesPerComponent} FROM {Identifier(tableName)} WHERE typeof({column}) = 'blob' AND length({column}) > 0 AND length({column}) % {VectorBlobEncoding.BytesPerComponent} = 0 LIMIT 1)";
        }

        private static string Row(string tableName, string columnName) => $"TableName = {Literal(tableName)} AND ColumnName = {Literal(columnName)}";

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
