namespace Bam.Data
{
    /// <summary>
    /// A <see cref="VectorDistanceOrdering"/> for providers that rank with a SQL function rather than an operator
    /// (SQLite, bam.data#6). Renders <c>{column} IS NULL, {function}({column}, {prefix}{column}{number})</c>, so rows
    /// with no vector sort last whatever the function returns for them.
    /// </summary>
    public class VectorDistanceFunctionOrdering : VectorDistanceOrdering
    {
        /// <summary>
        /// Initializes a new VectorDistanceFunctionOrdering.
        /// </summary>
        /// <param name="column">The vector column to measure distance against.</param>
        /// <param name="functionName">The SQL distance function, e.g. <c>vec_distance_cosine</c>.</param>
        /// <param name="value">The query vector.</param>
        /// <param name="distance">The distance semantics the function computes.</param>
        /// <param name="number">An optional parameter number for parameterized queries.</param>
        public VectorDistanceFunctionOrdering(string column, string functionName, Vector value, VectorDistance distance, int? number = null)
            : base(column, functionName, value, distance, string.Empty, number)
        {
            this.FunctionName = functionName;
        }

        /// <summary>
        /// Gets the SQL distance function's name.
        /// </summary>
        public string FunctionName { get; }

        /// <summary>
        /// Renders the ordering expression, e.g. <c>[Embedding] IS NULL, vec_distance_cosine([Embedding], @Embedding1)</c>.
        /// </summary>
        public override string ToString()
        {
            string column = ColumnNameFormatter(ColumnName);
            return string.Format("{0} IS NULL, {1}({0}, {2}{3}{4})", column, FunctionName, ParameterPrefix, ColumnName, Number);
        }
    }
}
