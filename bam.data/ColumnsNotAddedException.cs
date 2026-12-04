namespace Bam.Data
{
    /// <summary>
    /// Thrown when ensuring a schema wrote an add for a column that an existing table lacked, and the table still lacks
    /// it after the script ran (bam.data#61). The add failed, most often because the column is NOT NULL with no
    /// default and the provider refuses that on an existing table. Inserts and selects that name the column will fail
    /// until it exists, so this is reported rather than tolerated like a table that already exists.
    /// </summary>
    public class ColumnsNotAddedException : Exception
    {
        /// <summary>
        /// Creates the exception for the columns that are still missing.
        /// </summary>
        /// <param name="missing">The columns that are still missing.</param>
        public ColumnsNotAddedException(IReadOnlyList<AddedColumn> missing)
            : base($"Could not add {missing.Count} column(s) to existing tables: {string.Join(", ", missing.Select(column => $"{column.TableName}.{column.ColumnName}"))}. A NOT NULL column needs a default to be added to an existing table, or a manual ALTER TABLE.")
        {
            Missing = missing;
        }

        /// <summary>
        /// Gets the columns that are still missing.
        /// </summary>
        public IReadOnlyList<AddedColumn> Missing { get; }
    }
}
