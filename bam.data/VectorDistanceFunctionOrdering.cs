namespace Bam.Data
{
    /// <summary>
    /// A <see cref="VectorDistanceOrdering"/> for providers that rank with a SQL function rather than an operator
    /// (SQLite, bam.data#6). Renders <c>{function}({column}, {prefix}{column}{number}) NULLS LAST</c>. The function
    /// returns NULL for a row with no vector, a zero vector's cosine distance and a NaN distance, and SQLite sorts NULL
    /// first in ascending order, so <c>NULLS LAST</c> is what keeps every such row behind the real matches.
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
        /// Renders the ordering expression, e.g. <c>vec_distance_cosine([Embedding], @Embedding1) NULLS LAST</c>.
        /// </summary>
        public override string ToString()
        {
            return string.Format("{0}({1}, {2}{3}{4}) NULLS LAST", FunctionName, ColumnNameFormatter(ColumnName), ParameterPrefix, ColumnName, Number);
        }
    }
}
