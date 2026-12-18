namespace Bam.Data
{
    /// <summary>
    /// A typed query filter that supports operator overloading for building SQL WHERE clauses with type-safe column references.
    /// </summary>
    /// <typeparam name="C">The column/filter token type that defines available columns.</typeparam>
    public class QueryFilter<C> : QueryFilter, IQueryFilter<C> where C : IFilterToken, new()
    {
        /// <summary>
        /// Initializes a new empty QueryFilter.
        /// </summary>
        public QueryFilter() : base()
        {

        }

        /// <summary>
        /// Initializes a new QueryFilter from an existing filter token.
        /// </summary>
        /// <param name="filter">The filter token to initialize from.</param>
        public QueryFilter(IFilterToken filter)
            : base(filter)
        {
        }

        /// <summary>
        /// Initializes a new QueryFilter for the specified column name.
        /// </summary>
        /// <param name="columnName">The column name for this filter.</param>
        public QueryFilter(string columnName)
            : base(columnName)
        {
        }

        /// <summary>
        /// Adds a filter token to this query filter.
        /// </summary>
        /// <param name="c">The filter token to add.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> Add(IFilterToken c)
        {
            this._filters.Add(c);
            return this;
        }

        internal QueryValue ToQueryValue(ulong value)
        {
            // A generated columns class knows its key column (KeyColumn) and its foreign keys (IsForeignKey). A filter
            // built directly as QueryFilter<C> knows neither, so ask a C for the same column instead (bam.data#96 r1, r2).
            QueryFilter column = Typed();
            QueryFilter? keyColumnFilter = column.Property<QueryFilter>("KeyColumn", false);
            if (keyColumnFilter?.ColumnName?.Equals(ColumnName) == true)
            {
                return new DaoId(value, column) { IdentifierName = keyColumnFilter.ColumnName };
            }

            return new QueryValue(value, column);
        }

        private QueryFilter Typed()
        {
            if (GetType() == typeof(QueryFilter<C>) && new C() is QueryFilter typed)
            {
                typed.ColumnName = ColumnName;
                return typed;
            }

            return this;
        }

        /// <summary>
        /// Adds a comparison with a <see cref="ulong"/> value and returns this filter typed, for the operators; the
        /// binding is <see cref="AddUlongComparison"/>'s. Before bam.data#86 a range bound was mapped on every column,
        /// so <c>Id &gt; n</c> compared against a value near <see cref="long.MinValue"/> and matched every row.
        /// </summary>
        /// <param name="oper">The operator: <c>=</c>, <c>&lt;&gt;</c>, <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c> or <c>&gt;=</c>.</param>
        /// <param name="value">The value.</param>
        /// <returns>This filter.</returns>
        internal QueryFilter<C> AddUlong(string oper, ulong value)
        {
            AddUlongComparison(oper, value);
            return this;
        }

        /// <summary>
        /// Adds a comparison with a <see cref="ulong"/> value, bound by this column's kind: mapped to
        /// <see cref="long"/> for a plain column, as ulong columns are stored, and raw for a key or foreign-key column.
        /// A raw value above <see cref="long.MaxValue"/> is saturated (<see cref="QueryFilter.SaturateRawUlong"/>), so
        /// an equality matches nothing instead of scanning and a range doesn't invert (bam.data#86, #93).
        /// </summary>
        /// <param name="oper">The operator: <c>=</c>, <c>&lt;&gt;</c>, <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c> or <c>&gt;=</c>.</param>
        /// <param name="value">The value.</param>
        /// <returns>This filter.</returns>
        internal override QueryFilter AddUlongComparison(string oper, ulong value)
        {
            object bound = ToQueryValue(value).GetValue();
            SaturateRawUlong(ref oper, ref bound);
            Add(new Comparison(ColumnName, oper, bound));
            return this;
        }

        /// <summary>
        /// Binds each value of an <c>In</c> list: a <see cref="ulong"/> by this column's kind, anything else unchanged.
        /// A raw <see cref="ulong"/> above <see cref="long.MaxValue"/> can't equal a stored key, so it is left out
        /// rather than bound as a number that makes the lookup scan the table (bam.data#93).
        /// </summary>
        private object[] BindInValues(IEnumerable<object> values)
        {
            List<object> bound = new List<object>();
            foreach (object value in values)
            {
                object binding = value is ulong unsigned ? ToQueryValue(unsigned).GetValue() : value;
                if (binding is ulong raw && raw > long.MaxValue)
                {
                    continue;
                }

                bound.Add(binding);
            }

            return bound.ToArray();
        }

        private void AddIn(object[] bound)
        {
            if (bound.Length == 0)
            {
                // Every value was out of range, so nothing can match.
                Add(new Comparison(ColumnName, ">", long.MaxValue));
                return;
            }

            Add(new InComparison(ColumnName, bound));
        }

        internal new QueryFilter<C> AddRange(IEnumerable<IFilterToken> filters)
        {
            this._filters.AddRange(filters);
            return this;
        }

        internal QueryFilter<C> AddRange(QueryFilter<C> builder)
        {
            this._filters.AddRange(builder.Filters);
            return this;
        }

        /// <summary>
        /// Adds a LIKE comparison that matches values starting with the specified value.
        /// </summary>
        /// <param name="value">The prefix to match.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> StartsWith(object value)
        {
            this.Add(new StartsWithComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a NOT LIKE comparison that excludes values starting with the specified value.
        /// </summary>
        /// <param name="value">The prefix to exclude.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> DoesntStartWith(object value)
        {
            this.Add(new DoesntStartWithComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a NOT LIKE comparison that excludes values ending with the specified value.
        /// </summary>
        /// <param name="value">The suffix to exclude.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public QueryFilter<C> DoesntEndWith(object value)
        {
            this.Add(new DoesntEndWithComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a NOT LIKE comparison that excludes values containing the specified substring.
        /// </summary>
        /// <param name="value">The substring to exclude.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> DoesntContain(object value)
        {
            this.Add(new DoesntContainComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a LIKE comparison that matches values ending with the specified value.
        /// </summary>
        /// <param name="value">The suffix to match.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> EndsWith(object value)
        {
            this.Add(new EndsWithComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a LIKE comparison that matches values containing the specified substring.
        /// </summary>
        /// <param name="value">The substring to match.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> Contains(object value)
        {
            this.Add(new ContainsComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds a comparison that matches values containing <paramref name="value"/> literally, ignoring case, the same way on
        /// every provider (<see cref="ContainsIgnoringCaseComparison"/>).
        /// </summary>
        /// <param name="value">The text to find.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> ContainsIgnoringCase(object value)
        {
            this.Add(new ContainsIgnoringCaseComparison(this.ColumnName, value));
            return this;
        }

        /// <summary>
        /// Adds an equality comparison for this column and the specified value.
        /// </summary>
        /// <param name="value">The value to compare for equality. A <see cref="ulong"/> binds the way <c>==</c> does:
        /// raw on a key or foreign-key column, mapped to <see cref="long"/> on a plain one (bam.data#92).</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public override QueryFilter IsEqualTo(object value)
        {
            if (value is ulong unsigned)
            {
                return AddUlongComparison("=", unsigned);
            }

            this.Add(new Comparison(ColumnName, "=", Query.Value(value).GetValue()));
            return this;
        }

        /// <summary>
        /// Adds an inequality comparison for this column and the specified value.
        /// </summary>
        /// <param name="value">The value to compare for inequality. A <see cref="ulong"/> binds the way <c>!=</c> does:
        /// raw on a key or foreign-key column, mapped to <see cref="long"/> on a plain one (bam.data#92).</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public override QueryFilter IsNotEqualTo(object value)
        {
            if (value is ulong unsigned)
            {
                return AddUlongComparison("<>", unsigned);
            }

            this.Add(new Comparison(ColumnName, "<>", Query.Value(value).GetValue()));
            return this;
        }

        /// <summary>
        /// Adds an InComparison only if the specified object array is not empty
        /// </summary>
        /// <param name="values"></param>
        /// <returns></returns>
        public QueryFilter<C> InIfNotEmpty(object[] values)
        {
            if (values != null && values.Length > 0)
            {
                return In(values);
            }
            else
            {
                return this;
            }
        }

        /// <summary>
        /// Adds an InComparison if the specified object array is not null and is not empty.
        /// </summary>
        /// <remarks>
        /// Boxed <see cref="ulong"/> values are bound the way <c>==</c> binds them: mapped to <see cref="long"/> for a
        /// plain column, raw for a key or foreign-key column (bam.data#54). Other values pass through unchanged. A raw
        /// key or foreign-key value above <see cref="long.MaxValue"/> can't match a stored key, so it is left out; when
        /// no value is left, the filter matches nothing (bam.data#93).
        /// </remarks>
        public new QueryFilter<C> In(params object[] values)
        {
            if (values != null && values.Length > 0)
            {
                AddIn(BindInValues(values));
            }
            return this;
        }

        /// <summary>
        /// Adds an IN comparison with the specified unsigned long values.
        /// </summary>
        /// <param name="values">The unsigned long values to match against.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        /// <remarks>
        /// Each value is bound the way <c>==</c> binds it: mapped to <see cref="long"/> for a plain column, as
        /// <see cref="ulong"/> columns are stored, and raw for a key or foreign-key column. Binding the raw values made an
        /// <c>In</c> over a plain <see cref="ulong"/> column match nothing (bam.data#54). A raw key or foreign-key value
        /// above <see cref="long.MaxValue"/> can't match a stored key, so it is left out; when no value is left, the
        /// filter matches nothing (bam.data#93).
        /// </remarks>
        public QueryFilter<C> In(ulong[] values)
        {
            if (values != null && values.Length > 0)
            {
                AddIn(BindInValues(values.Cast<object>()));
            }
            return this;
        }

        /// <summary>
        /// Adds an IN comparison with the specified long values.
        /// </summary>
        /// <param name="values">The long values to match against.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> In(long[] values)
        {
            if (values != null && values.Length > 0)
            {
                Add(new InComparison(ColumnName, values));
            }
            return this;
        }

        /// <summary>
        /// Adds an IN comparison with the specified string values.
        /// </summary>
        /// <param name="values">The string values to match against.</param>
        /// <returns>This QueryFilter instance for method chaining.</returns>
        public new QueryFilter<C> In(string[] values)
        {
            if (values != null && values.Length > 0)
            {
                Add(new InComparison(ColumnName, values));
            }
            return this;
        }

        public QueryFilter<C> And(QueryFilter<C> c)
        {
            return Add(new LiteralFilterToken(" AND "))
                .AddRange(c);
        }

        public QueryFilter<C> Or(QueryFilter<C> c)
        {
            return Add(new LiteralFilterToken(" OR "))
                .AddRange(c);
        }

        public static QueryFilter<C> operator &(QueryFilter<C> one, QueryFilter<C> two)
        {
            return ParenConcat(one, " AND ", two);
        }

        public static QueryFilter<C> operator |(QueryFilter<C> one, QueryFilter<C> two)
        {
            return ParenConcat(one, " OR ", two);
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, DBNull value)
        {
            c.Add(new NullComparison(c.ColumnName, "IS"));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, DBNull value)
        {
            c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, DaoId daoId)
        {
            if (c.ColumnName.Equals(daoId.IdentifierName))
            {
                c.Add(new Comparison(c.ColumnName, "=", daoId.GetRawValue()));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", daoId.GetValue(true)));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, DaoId daoId)
        {
            if (c.ColumnName.Equals(daoId.IdentifierName))
            {
                c.Add(new Comparison(c.ColumnName, "<>", daoId.GetRawValue()));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", daoId.GetValue(true)));
            }

            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong("<>", value);
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong("=", value);
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, "=", value));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, "<>", value));
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, int value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, "=", value));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, "<>", value));
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, uint value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }


        public static QueryFilter<C> operator <(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong("<", value);
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong(">", value);
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong("<=", value);
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, ulong value)
        {
            return c.AddUlong(">=", value);
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, object value)
        {
            if (value is ulong unsigned)
            {
                return c.AddUlong("<", unsigned);
            }

            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, object value)
        {
            if (value is ulong unsigned)
            {
                return c.AddUlong(">", unsigned);
            }

            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, object value)
        {
            if (value is ulong unsigned)
            {
                return c.AddUlong("<=", unsigned);
            }

            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, object value)
        {
            if (value is ulong unsigned)
            {
                return c.AddUlong(">=", unsigned);
            }

            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, "=", value));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, "<>", value));
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, long value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, "=", value));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, "<>", value));
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, decimal value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, int? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", value));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, int? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", value));
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, int? value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value!));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, int? value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value!));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, int? value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value!));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, int? value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value!));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, uint? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", value));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, uint? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", value));
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, uint? value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value!));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, uint? value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value!));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, uint? value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value!));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, uint? value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value!));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.AddUlong("=", value.Value);
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.AddUlong("<>", value.Value);
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                // As the untyped operator does: a null bound is passed through rather than throwing.
                c.Add(new Comparison(c.ColumnName, "<", value!));
                return c;
            }

            return c.AddUlong("<", value.Value);
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                // As the untyped operator does: a null bound is passed through rather than throwing.
                c.Add(new Comparison(c.ColumnName, ">", value!));
                return c;
            }

            return c.AddUlong(">", value.Value);
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                // As the untyped operator does: a null bound is passed through rather than throwing.
                c.Add(new Comparison(c.ColumnName, "<=", value!));
                return c;
            }

            return c.AddUlong("<=", value.Value);
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, ulong? value)
        {
            if (value == null)
            {
                // As the untyped operator does: a null bound is passed through rather than throwing.
                c.Add(new Comparison(c.ColumnName, ">=", value!));
                return c;
            }

            return c.AddUlong(">=", value.Value);
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, decimal? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", value));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, decimal? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", value));
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, decimal? value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value!));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, decimal? value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value!));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, decimal? value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value!));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, decimal? value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value!));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, string value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", value));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, string value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", value));
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, string value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, string value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, string value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, string value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, "=", value));
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, "<>", value));
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, DateTime value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value));
            return c;
        }

        public static QueryFilter<C> operator ==(QueryFilter<C> c, DateTime? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "=", value));
            }
            return c;
        }

        public static QueryFilter<C> operator !=(QueryFilter<C> c, DateTime? value)
        {
            if (value == null)
            {
                c.Add(new NullComparison(c.ColumnName, "IS NOT"));
            }
            else
            {
                c.Add(new Comparison(c.ColumnName, "<>", value));
            }
            return c;
        }

        public static QueryFilter<C> operator <(QueryFilter<C> c, DateTime? value)
        {
            c.Add(new Comparison(c.ColumnName, "<", value!));
            return c;
        }

        public static QueryFilter<C> operator >(QueryFilter<C> c, DateTime? value)
        {
            c.Add(new Comparison(c.ColumnName, ">", value!));
            return c;
        }

        public static QueryFilter<C> operator <=(QueryFilter<C> c, DateTime? value)
        {
            c.Add(new Comparison(c.ColumnName, "<=", value!));
            return c;
        }

        public static QueryFilter<C> operator >=(QueryFilter<C> c, DateTime? value)
        {
            c.Add(new Comparison(c.ColumnName, ">=", value!));
            return c;
        }

        public static bool operator true(QueryFilter<C> e)
        {
            return false;
        }

        public static bool operator false(QueryFilter<C> e)
        {
            return false;
        }

        private static QueryFilter<C> ParenConcat(QueryFilter<C> one, string middle, QueryFilter<C> two)
        {
            QueryFilter<C> newBuilder = new QueryFilter<C>();
            newBuilder.Add(new OpenParen())
                .AddRange(one)
                .Add(new CloseParen())
                .Add(new LiteralFilterToken(middle))
                .Add(new OpenParen())
                .AddRange(two)
                .Add(new CloseParen());
            return newBuilder;
        }

        public override bool Equals(object? obj)
        {
            if (obj != null)
            {
                if (obj is QueryFilter<C> queryFilter)
                {
                    return queryFilter.Parse().Equals(this.Parse());
                }
                else
                {
                    return base.Equals(obj);
                }
            }
            else
            {
                return base.Equals(obj!);
            }
        }

        public override int GetHashCode()
        {
            return this.Parse().GetHashCode();
        }
    }

}
