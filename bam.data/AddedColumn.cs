namespace Bam.Data
{
    /// <summary>
    /// A column that a <see cref="SchemaWriter"/> wrote an add for, because its table existed without it (bam.data#61).
    /// </summary>
    /// <param name="TableName">The table the column was added to.</param>
    /// <param name="ColumnName">The column's name.</param>
    public sealed record AddedColumn(string TableName, string ColumnName);
}
