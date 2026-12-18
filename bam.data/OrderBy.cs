/*
	Copyright © Bryan Apellanes 2015  
*/

namespace Bam.Data
{
    /// <summary>
    /// Provides a static convenience method for creating OrderBy instances.
    /// </summary>
    public static class Order
    {
        /// <summary>
        /// Creates an OrderBy clause for the specified column and sort order.
        /// </summary>
        /// <typeparam name="C">The query filter/column type.</typeparam>
        /// <param name="column">Function selecting the column to order by.</param>
        /// <param name="order">The sort order direction.</param>
        /// <returns>A new OrderBy instance.</returns>
        public static OrderBy<C> By<C>(Func<C, C> column, SortOrder order = SortOrder.Descending) where C: IQueryFilter, IFilterToken, new()
        {
            return new OrderBy<C>(column, order);
        }
    }

    /// <summary>
    /// Represents an ORDER BY clause for a typed query.
    /// </summary>
    /// <typeparam name="C">The query filter/column type.</typeparam>
    public class OrderBy<C>: IOrderBy<C> where C : IQueryFilter, IFilterToken, new()
    {
        /// <summary>
        /// Initializes a new OrderBy with the specified column selector and sort order.
        /// </summary>
        /// <param name="column">Function selecting the column to order by.</param>
        /// <param name="order">The sort order direction.</param>
        public OrderBy(Func<C, C> column, SortOrder order)
        {
            this.SortOrder = order;
            C c = new C();
            this.Column = column(c);
            _thenBy = new List<OrderByColumn<C>>();
        }

        private readonly List<OrderByColumn<C>> _thenBy;

        /// <summary>
        /// Adds a further sort column, applied when the columns before it tie (bam.data#101).  Each column keeps its own
        /// direction, so <c>Order.By(c => c.Count).ThenBy(c => c.Id, SortOrder.Ascending)</c> sorts count high to low and
        /// breaks ties by id low to high.  Without a unique last column, rows that tie on every column can come back in any
        /// order (Postgres doesn't keep insertion order), so pages cut by a row limit can differ between runs.
        /// </summary>
        /// <param name="column">Function selecting the column.</param>
        /// <param name="order">That column's direction.</param>
        /// <returns>This instance, for chaining.</returns>
        public OrderBy<C> ThenBy(Func<C, C> column, SortOrder order)
        {
            ArgumentNullException.ThrowIfNull(column);
            _thenBy.Add(new OrderByColumn<C>(column(new C()), order));
            return this;
        }

        /// <summary>
        /// Gets every sort column in order: <see cref="Column"/> first, then each <see cref="ThenBy"/> column.
        /// </summary>
        public IReadOnlyList<OrderByColumn<C>> Columns
        {
            get
            {
                List<OrderByColumn<C>> columns = new List<OrderByColumn<C>> { new OrderByColumn<C>(Column, SortOrder) };
                columns.AddRange(_thenBy);
                return columns;
            }
        }

        /// <summary>
        /// Gets the column to order by.
        /// </summary>
        public C Column { get; private set; }
        /// <summary>
        /// Gets the sort order direction.
        /// </summary>
        public SortOrder SortOrder { get; private set; }
    }

    /// <summary>
    /// One column of an <see cref="OrderBy{C}"/> and its direction.
    /// </summary>
    /// <typeparam name="C">The query filter/column type.</typeparam>
    /// <param name="Column">The column.</param>
    /// <param name="SortOrder">The column's direction.</param>
    public sealed record OrderByColumn<C>(C Column, SortOrder SortOrder) where C : IQueryFilter, IFilterToken, new();
}
