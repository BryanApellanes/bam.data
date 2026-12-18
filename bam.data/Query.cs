/*
	Copyright © Bryan Apellanes 2015  
*/

namespace Bam.Data
{
    /// <summary>
    /// Convenience entry point for contextually readable syntax; the same as Filter
    /// </summary>
    public static class Query
	{
        public static QueryValue Value(object value)
        {
            return new QueryValue(value);
        }
        /// <summary>
        /// Convenience entry point to
        /// creating a QueryFilter
        /// </summary>
        /// <remarks>
        /// The filter is untyped: it binds a <see cref="ulong"/> raw, as a key or foreign-key column holds it. Compare a
        /// plain <see cref="ulong"/> column through the generated <see cref="QueryFilter{C}"/> columns class instead,
        /// which binds by column kind (bam.data#93).
        /// </remarks>
        /// <param name="columnName"></param>
        /// <returns></returns>
		public static QueryFilter Where(string columnName)
		{
			return new QueryFilter(columnName);
		}

        /// <summary>
        /// Convenience entry point to
        /// creating a QueryFilter
        /// </summary>
        /// <param name="query"></param>
        /// <returns></returns>
        public static QueryFilter Where(dynamic query)
        {
            return QueryFilter.FromDynamic(query);
        }
	}


}
