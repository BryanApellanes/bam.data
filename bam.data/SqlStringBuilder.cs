/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Text;
using System.Data;
using System.Data.Common;

namespace Bam.Data
{
    /// <summary>
    /// Builds SQL statements (SELECT, INSERT, UPDATE, DELETE) with parameterized queries and provides execution methods.
    /// </summary>
    public partial class SqlStringBuilder : IHasFilters, ISqlStringBuilder
    {
        const string InsertFormat = "INSERT INTO {0} ";
        StringBuilder _stringBuilder = null!;
        protected List<IParameterInfo> parameters = null!;
        public static implicit operator string(SqlStringBuilder sqlStringBuilder)
        {
            return sqlStringBuilder.Render();
        }

        /// <summary>
        /// Initializes a new SqlStringBuilder with default formatters and reset state.
        /// </summary>
        public SqlStringBuilder()
        {
            Reset();
            TableNameFormatter = t => string.Format("[{0}]", t);
            ColumnNameFormatter = c => string.Format("[{0}]", c);
            Executed += (s, d) =>
            {
                s.Reset();
            };
        }

        public SqlStringBuilder(string command)
            : this()
        {
            this._stringBuilder = new StringBuilder(command);
        }

        /// <summary>
        /// Resets the builder to its initial empty state.
        /// </summary>
        public virtual void Reset()
        {
            _stringBuilder = new StringBuilder();
            this.GoText = ";\r\n";
            this.parameters = new List<IParameterInfo>();
            NextNumber = 1;
            PendingRowCap = 0;
        }

        /// <summary>
        /// Gets or sets the function used to format table names in SQL (e.g., adding brackets).
        /// </summary>
        public Func<string, string> TableNameFormatter
        {
            get;
            set;
        }

        /// <summary>
        /// Gets or sets the function used to format column names in SQL (e.g., adding brackets).
        /// </summary>
        public Func<string, string> ColumnNameFormatter
        {
            get;
            set;
        }

        /// <summary>
        /// Event raised after the SQL is executed against a database.
        /// </summary>
        public event SqlExecuteDelegate Executed;
        
        /// <summary>
        /// Executes the SQL and returns a DataTable, then fires the Executed event.
        /// </summary>
        /// <param name="db">The database to execute against.</param>
        /// <returns>A DataTable containing the results.</returns>
        public DataTable ExecuteGetDataTable(IDatabase db)
        {
            DataTable table = GetDataTable(db);
            OnExecuted(db);
            return table;
        }

        /// <summary>
        /// Gets a DataTable by executing the SQL against the specified database.
        /// </summary>
        /// <param name="db">The database to execute against.</param>
        /// <returns>A DataTable containing the results, or null if the SQL is empty.</returns>
        public DataTable GetDataTable(IDatabase db)
        {
            if (!string.IsNullOrEmpty(this))
            {
                DbParameter[] dbParameters = db.ServiceProvider.Get<IParameterBuilder>().GetParameters(this);
                DataTable val = db.GetDataTable(this, CommandType.Text, dbParameters);
                return val;
            }
            else
            {
                return null!;
            }
        }

        /// <summary>
        /// Attempts to execute the SQL, returning true if no exception occurred.
        /// </summary>
        /// <param name="db">The database to execute against.</param>
        /// <returns>True if execution succeeded.</returns>
        public bool TryExecute(IDatabase db)
        {
            return TryExecute(db, out Exception ignore);
        }

        /// <summary>
        /// Tries to execute the script by wrapping a call to Execute
        /// in a try catch; will return true if no exception occurred.
        /// </summary>
        /// <param name="db"></param>
        /// <param name="ex"></param>
        /// <returns></returns>
        public bool TryExecute(IDatabase db, out Exception ex)
        {
            ex = null!;
            try
            {
                Execute(db);
            }
            catch (Exception e)
            {
                ex = e;
            }

            return ex == null;
        }

        /// <summary>
        /// Executes the SQL against the specified database.
        /// </summary>
        /// <param name="db">The database to execute against.</param>
        public virtual void Execute(IDatabase db)
        {
            if (!string.IsNullOrWhiteSpace(this))
            {
                db.ExecuteSql(this, CommandType.Text, db.ServiceProvider.Get<IParameterBuilder>().GetParameters(this));
                OnExecuted(db);
            }
        }

        /// <summary>
        /// Executes the SQL and returns typed results via a data reader.
        /// </summary>
        /// <typeparam name="T">The type to map each row to.</typeparam>
        /// <param name="db">The database to execute against.</param>
        /// <returns>An enumerable of T instances.</returns>
        public IEnumerable<T> ExecuteReader<T>(IDatabase db) where T : class, new()
        {
            if (!string.IsNullOrWhiteSpace(this))
            {
                return db.ExecuteReader<T>(this, (dr) => OnExecuted(db));
            }
            return new List<T>();
        }

        public virtual DataSet ExecuteGetDataSet(IDatabase db)
        {
            DataSet dataSet = GetDataSet(db);
            OnExecuted(db);
            return dataSet;
        }

        public virtual DataSet GetDataSet(IDatabase db, bool releaseConnection = true, DbConnection? conn = null!, DbTransaction? tx = null)
        {
            if (conn == null)
            {
                conn = db.GetDbConnection();
            }
            if (db.ServiceProvider.TryGet(out IParameterBuilder parameterBuilder))
            {
                return db.GetDataSetFromSql(this, CommandType.Text, releaseConnection, conn, tx!, parameterBuilder.GetParameters(this));
            }
            else
            {
                Args.Throw<InvalidOperationException>("Unable to get IParameterBuilder for the database with connection string ({0}), should you specify a Database instance of your own instead of depending on the default database initializer?  Be sure to call the appropriate Registrar method first", db.ConnectionString!);
                return null!;
            }
        }

        /// <summary>
        /// Gets the filter tokens (parameters) for this SQL builder.
        /// </summary>
        public IEnumerable<IFilterToken> Filters => this.parameters.ToArray();

        /// <summary>
        /// Gets or sets the text used as a statement separator (default is ";\r\n").
        /// </summary>
        public string GoText { get; set; } = null!;

        /// <summary>
        /// Gets or sets the next parameter number to assign.
        /// </summary>
        public int? NextNumber { get; set; }

        /// <summary>
        /// Appends GoText to the end of the current string
        /// </summary>
        /// <returns></returns>
        public virtual ISqlStringBuilder Go()
        {
            FlushRowCap();
            string soFar = _stringBuilder.ToString();
            if (!string.IsNullOrEmpty(soFar) && !soFar.EndsWith(GoText))
            {
                _stringBuilder.Append(GoText);
            }
            return this;
        }

        public virtual ISqlStringBuilder Update(IDao instance)
        {
            return Update(instance.TableName(), instance.GetNewAssignValues());
        }

        public virtual ISqlStringBuilder Update<T>(T instance) where T : IDao
        {
            return Update(Dao.TableName(instance), instance.GetNewAssignValues());
        }

        public virtual ISqlStringBuilder Update(string tableName, dynamic valueAssignments)
        {
            IEnumerable<AssignValue> values = AssignValue.FromDynamic(valueAssignments, ColumnNameFormatter);
            return Update(tableName, values.ToArray());
        }

        public virtual ISqlStringBuilder Update(string tableName, Dictionary<string, object> valueAssignments)
        {
            IEnumerable<AssignValue> values = AssignValue.FromDictionary<string, object>(valueAssignments, ColumnNameFormatter);
            return Update(tableName, values.ToArray());
        }

        public virtual ISqlStringBuilder Update(string tableName, params AssignValue[] values)
        {
            _stringBuilder.AppendFormat("UPDATE {0} ", TableNameFormatter(tableName));
            SetFormat set = new SetFormat();
            foreach (AssignValue value in values)
            {
                set.AddAssignment(value);
            }

            set.StartNumber = NextNumber;
            _stringBuilder.Append(set.Parse());
            NextNumber = set.NextNumber;
            this.parameters.AddRange(set.Parameters);
            return this;
        }

        public virtual ISqlStringBuilder Insert<T>(T instance) where T : IDao, new()
        {
            return Insert(Dao.TableName(instance), instance.GetNewAssignValues());
        }

        public virtual ISqlStringBuilder Insert(IDao instance)
        {
            return Insert(Dao.TableName(instance.GetType()), instance.GetNewAssignValues());
        }

        public virtual ISqlStringBuilder Insert(string tableName, dynamic valueAssignments)
        {
            IEnumerable<AssignValue> values = AssignValue.FromDynamic(valueAssignments, ColumnNameFormatter);
            return Insert(tableName, values.ToArray());
        }
        public virtual ISqlStringBuilder Insert(string tableName, params AssignValue[] values)
        {
            return FormatInsert<InsertFormat>(tableName, values);
        }

        public virtual ISqlStringBuilder FormatInsert<T>(string tableName, params AssignValue[] values) where T : SetFormat, new()
        {
            _stringBuilder.AppendFormat(InsertFormat, TableNameFormatter(tableName));
            T insert = new T();
            foreach (AssignValue value in values)
            {
                insert.ColumnNameFormatter = ColumnNameFormatter;
                insert.AddAssignment(value);
            }

            insert.StartNumber = NextNumber;
            _stringBuilder.Append(insert.Parse());
            NextNumber = insert.NextNumber;
            parameters.AddRange(insert.Parameters);
            return this;
        }
        /// <summary>
        /// Gets or sets whether to use SELECT * instead of listing column names.
        /// </summary>
        public bool SelectStar { get; set; }

        public virtual ISqlStringBuilder Select<T>() where T: IDao, new()
        {
            return Select(Dao.TableName(typeof(T)), SelectStar ? "*": ColumnAttribute.GetColumns(typeof(T)).ToDelimited(c => GetSelectColumnExpression(c)));
        }

        public virtual ISqlStringBuilder Select(Type daoType)
        {
            return Select(Dao.TableName(daoType), SelectStar ? "*" : ColumnAttribute.GetColumns(daoType).ToDelimited(c => GetSelectColumnExpression(c)));
        }

        /// <summary>
        /// Gets the select-list expression for the specified column. The base implementation
        /// is the formatted column name; providers override to adapt columns whose native
        /// representation the driver cannot read directly (e.g. casting pgvector columns to text).
        /// </summary>
        /// <param name="column">The column to project.</param>
        protected virtual string GetSelectColumnExpression(ColumnAttribute column)
        {
            return ColumnNameFormatter(column.Name);
        }

        public virtual ISqlStringBuilder Select(Type daoType, params string[] columns)
        {
            return Select(Dao.TableName(daoType), NamedColumnExpressions(daoType, columns));
        }
        

        public virtual ISqlStringBuilder Select<T>(params string[] columns)
        {
            return Select(Dao.TableName(typeof(T)), NamedColumnExpressions(typeof(T), columns));
        }

        /// <summary>
        /// Select Top [topCount] of only <paramref name="columns"/> and the key column (bam.data#73), so a caller can
        /// list rows without reading their large columns. A Dao read from the result reads every column it left out as it
        /// reads a null (an empty string for text, null for a nullable number) and reports
        /// <see cref="Dao.IsPartiallyLoaded"/>. Saving it writes only the values set on it, and never mints a new Uuid for
        /// it; <see cref="Dao.Undo"/> restores only the columns it read; <see cref="Dao.Undelete"/> refuses it, since it
        /// would re-insert the omitted columns empty. No columns selects every column, the same as
        /// <see cref="SelectTop{T}(int)"/>.
        /// </summary>
        /// <typeparam name="T">The Dao type.</typeparam>
        /// <param name="topCount">The most rows to return.</param>
        /// <param name="columns">The columns to read, by column name.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="InvalidOperationException">A name is not a column of <typeparamref name="T"/>.</exception>
        public virtual ISqlStringBuilder SelectTop<T>(int topCount, params string[] columns) where T : IDao, new()
        {
            if (columns is null || columns.Length == 0)
            {
                return SelectTop<T>(topCount);
            }

            return SelectTop(topCount, Dao.TableName(typeof(T)), ProjectedColumnExpressions(typeof(T), columns));
        }

        /// <summary>
        /// The select-list expressions for <paramref name="columns"/> of <paramref name="daoType"/>, in the order given,
        /// each through <see cref="GetSelectColumnExpression"/> so a provider's adaptation applies. Names are checked
        /// unless <see cref="SelectStar"/> is set, as before; a name that isn't a column is then formatted as given.
        /// </summary>
        private string NamedColumnExpressions(Type daoType, string[] columns)
        {
            Dictionary<string, ColumnAttribute> known = ColumnsByName(daoType);
            foreach (string column in columns)
            {
                if (!SelectStar && (column is null || !known.ContainsKey(column)))
                {
                    throw new InvalidOperationException(string.Format("Invalid column specified {0}", ColumnNameFormatter(column ?? "null")));
                }
            }

            return columns.ToDelimited(c => c is not null && known.TryGetValue(c, out ColumnAttribute? column) ? GetSelectColumnExpression(column) : ColumnNameFormatter(c!));
        }

        /// <summary>
        /// The select-list expressions for the key column and <paramref name="columns"/> of <paramref name="daoType"/>, in
        /// declaration order and each once, through <see cref="GetSelectColumnExpression"/>. Every name must be a column.
        /// </summary>
        private string ProjectedColumnExpressions(Type daoType, string[] columns)
        {
            Dictionary<string, ColumnAttribute> known = ColumnsByName(daoType);
            foreach (string column in columns)
            {
                if (column is null || !known.ContainsKey(column))
                {
                    throw new InvalidOperationException(string.Format("Invalid column specified {0}", ColumnNameFormatter(column ?? "null")));
                }
            }

            string keyColumn = Dao.GetKeyColumnName(daoType);
            HashSet<string> wanted = new HashSet<string>(columns, StringComparer.Ordinal) { keyColumn };
            return ColumnAttribute.GetColumns(daoType)
                .Where(c => wanted.Remove(c.Name))
                .ToArray()
                .ToDelimited<ColumnAttribute>(c => GetSelectColumnExpression(c));
        }

        private static Dictionary<string, ColumnAttribute> ColumnsByName(Type daoType)
        {
            Dictionary<string, ColumnAttribute> byName = new Dictionary<string, ColumnAttribute>(StringComparer.Ordinal);
            foreach (ColumnAttribute column in ColumnAttribute.GetColumns(daoType))
            {
                byName.TryAdd(column.Name, column);
            }

            return byName;
        }

        /// <summary>
        /// Select Top [topCount].  Same as SelectTop
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="topCount"></param>
        /// <returns></returns>
        public virtual ISqlStringBuilder Top<T>(int topCount) where T : IDao, new()
        {
            return SelectTop<T>(topCount);
        }

        /// <summary>
        /// Select Top [topCount].  Same as Top
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="topCount"></param>
        /// <returns></returns>
        public virtual ISqlStringBuilder SelectTop<T>(int topCount) where T : IDao, new()
        {
            return SelectTop(topCount, Dao.TableName(typeof(T)), SelectStar ? "*" : ColumnAttribute.GetColumns(typeof(T)).ToDelimited(c => GetSelectColumnExpression(c)));
        }

        public virtual ISqlStringBuilder Select(string tableName, params string[] columnNames)
        {
            return SelectTop(-1, tableName, columnNames);
        }

        public virtual ISqlStringBuilder SelectTop(int topCount, string tableName, params string[] columnNames)
        {
            if (columnNames.Length == 0)
            {
                columnNames = new string[] { "*" };
            }

            string top = string.Empty;
            if (topCount > 0)
            {
                if (RowCap.Placement == RowCapPlacement.SelectClause)
                {
                    top = RowCap.Render(topCount);
                }
                else
                {
                    PendingRowCap = topCount;
                }
            }
            string cols = columnNames.ToDelimited(s => $"{s}");
            _stringBuilder.AppendFormat("SELECT {0}{1} FROM {2} ", top, cols, TableNameFormatter(tableName));
            return this;
        }

        /// <summary>
        /// The row cap dialect this builder renders when SelectTop or Top is called.
        /// The base builder emits T-SQL TOP (Microsoft SQL Server registers the base
        /// builder); providers whose dialect differs override this.
        /// </summary>
        protected virtual RowCapSyntax RowCap => RowCapSyntax.TSqlTop;

        /// <summary>
        /// A row cap recorded by SelectTop for dialects whose cap trails the statement
        /// (RowCapPlacement.StatementEnd).  Flushed into the SQL text by Go and included
        /// non-destructively by Render; cleared by Reset.  A pending cap attaches to the
        /// end of whatever text has been built when it is flushed or rendered, so separate
        /// each statement with Go before starting the next one — appending another
        /// statement while a cap is pending renders the cap after that later statement.
        /// </summary>
        protected int PendingRowCap
        {
            get;
            set;
        }

        /// <summary>
        /// Appends a pending statement-end row cap, if any, and clears it.
        /// </summary>
        protected void FlushRowCap()
        {
            if (PendingRowCap > 0)
            {
                _stringBuilder.Append(RowCap.Render(PendingRowCap));
                PendingRowCap = 0;
            }
        }

        /// <summary>
        /// Renders the SQL built so far, including any pending statement-end row cap,
        /// without mutating builder state.  All string materialization (the implicit
        /// string conversion and ToString) routes through this.
        /// </summary>
        protected virtual string Render()
        {
            if (PendingRowCap > 0)
            {
                return _stringBuilder.ToString() + RowCap.Render(PendingRowCap);
            }
            return _stringBuilder.ToString();
        }

        /// <summary>
        /// Select count from the table for the specified type T
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public virtual ISqlStringBuilder Count<T>() where T : IDao, new()
        {
            return SelectCount<T>();
        }

        /// <summary>
        /// Select count from the table for the specified type T
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public virtual ISqlStringBuilder SelectCount<T>() where T : IDao, new()
        {
			return SelectCount(Dao.TableName(typeof(T)));
        }

        /// <summary>
        /// Select count from the specified table
        /// </summary>
        /// <param name="tableName"></param>
        /// <returns></returns>
		public virtual ISqlStringBuilder Count(string tableName)
		{
			return SelectCount(tableName);
		}

		public virtual ISqlStringBuilder SelectCount(string tableName)
		{
			_stringBuilder.AppendFormat("SELECT COUNT(*) FROM {0} ", TableNameFormatter(tableName));
			return this;
		}

        public virtual ISqlStringBuilder Delete(string tableName)
        {
			_stringBuilder.AppendFormat("DELETE FROM {0} ", TableNameFormatter(tableName));
            return this;
        }

        public ISqlStringBuilder Where<C>(Func<C, IQueryFilter> where) where C : IQueryFilter, IFilterToken, new()
        {
            C columns = new C();
            IQueryFilter filter = where(columns);
            Where(filter);            
            return this;
        }

        public ISqlStringBuilder OrderBy<C>(IOrderBy<C> orderBy) where C : IQueryFilter, IFilterToken, new()
        {
            ISqlStringBuilder ordered = OrderBy(orderBy.Column.ToString()!, orderBy.SortOrder);
            if (orderBy is OrderBy<C> list)
            {
                // The first column renders exactly as a single-column order always has; ties go to the rest (bam.data#101).
                foreach (OrderByColumn<C> then in list.Columns.Skip(1))
                {
                    _stringBuilder.AppendFormat(", {0} {1}", ColumnNameFormatter(then.Column.ToString()!), GetSortOrder(then.SortOrder));
                }
            }
            return ordered;
        }

        public virtual ISqlStringBuilder Where(IQueryFilter filter)
        {
            WhereFormat where = new WhereFormat(filter)
            {
                StartNumber = NextNumber
            };
            _stringBuilder.Append(where.Parse());
            NextNumber = where.NextNumber;
            this.parameters.AddRange(where.Parameters);
            return this;
        }

        public virtual ISqlStringBuilder Where(string columnName, object value)
        {
            return Where(new AssignValue(columnName, value, ColumnNameFormatter));
        }

        public virtual ISqlStringBuilder Where(dynamic parameters)
        {
            IEnumerable<AssignValue> values = AssignValue.FromDynamic(parameters, ColumnNameFormatter);
            foreach(AssignValue value in values)
            {
                this.Where(value);
            }
            return this;
        }

        public virtual ISqlStringBuilder Where(AssignValue filter)
        {
            WhereFormat where = new WhereFormat() {ParameterPrefix = filter.ParameterPrefix};
            where.ColumnNameFormatter = filter.ColumnNameFormatter;
            where.StartNumber = NextNumber;
            where.AddAssignment(filter);
            _stringBuilder.Append(where.Parse());
            NextNumber = where.NextNumber;
            this.parameters.AddRange(where.Parameters);
            return this;
        }

        public virtual ISqlStringBuilder And(IQueryFilter filter)
        {
            AndFormat and = new AndFormat(filter)
            {
                StartNumber = NextNumber
            };
            _stringBuilder.Append(and.Parse());
            NextNumber = and.NextNumber;
            this.parameters.AddRange(and.Parameters);
            return this;
        }

        public virtual ISqlStringBuilder And(string columnName, object value)
        {
            return And(new AssignValue(columnName, value, ColumnNameFormatter));
        }

        public virtual ISqlStringBuilder And(dynamic parameters)
        {
            IEnumerable<AssignValue> values = AssignValue.FromDynamic(parameters, ColumnNameFormatter);
            foreach(AssignValue value in values)
            {
                this.Where(value);
            }
            return this;
        }
        
        public virtual ISqlStringBuilder And(AssignValue filter)
        {
            AndFormat where = new AndFormat() {ParameterPrefix = filter.ParameterPrefix};
            where.ColumnNameFormatter = filter.ColumnNameFormatter;
            where.StartNumber = NextNumber;
            where.AddAssignment(filter);
            _stringBuilder.Append(where.Parse());
            NextNumber = where.NextNumber;
            this.parameters.AddRange(where.Parameters);
            return this;
        }

        public virtual ISqlStringBuilder Id()
        {
            return Id("ID");
        }

        public virtual ISqlStringBuilder Id(string idAs)
        {
            _stringBuilder.AppendFormat("{0}SELECT @@IDENTITY AS {1}", this.GoText, idAs);
            return this;
        }

        /// <summary>
        /// Gets or sets the parameter info array for this SQL builder.
        /// </summary>
        public IParameterInfo[] Parameters
        {
            get
            {
                return parameters.ToArray();
            }
            set
            {
                this.parameters.Clear();
                this.parameters.AddRange(value);
            }
        }

        public virtual void CommentFormat(string format, params object[] args)
        {
            Comment(string.Format(format, args));
        }

        public virtual void Comment(string comment)
        {
            StringBuilder.AppendLine($"\r\n-- {comment.Replace("\r", "").Replace("\n", "").Trim()}");
        }

        public override string ToString()
        {
			return (string)this;
        }
		
		protected internal void OnExecuted(IDatabase db)
		{
            Executed?.Invoke(this, db);
        }
		
		public virtual ISqlStringBuilder OrderBy(string columnName, SortOrder order = SortOrder.Ascending)
		{
			_stringBuilder.AppendFormat("ORDER BY {0} {1}", ColumnNameFormatter(columnName), GetSortOrder(order));
			return this;
		}

        /// <summary>
        /// Orders results by vector distance from the specified value, nearest first. Providers that
        /// support vector similarity (e.g. PostgreSQL with pgvector) override this; the base
        /// implementation does not support it.
        /// </summary>
        /// <param name="columnName">The vector column to measure distance against.</param>
        /// <param name="value">The query vector.</param>
        /// <param name="distance">The distance semantics to order by.</param>
        /// <exception cref="NotSupportedException">Always thrown by this base implementation.</exception>
        public virtual ISqlStringBuilder OrderByNearest(string columnName, Vector value, VectorDistance distance)
        {
            throw new NotSupportedException($"{this.GetType().Name} does not support vector similarity ordering.");
        }

        /// <summary>
        /// Caps the number of rows returned by appending a LIMIT clause. Valid for LIMIT-dialect
        /// databases (SQLite, PostgreSQL, MySQL); providers whose dialect differs override or throw.
        /// </summary>
        /// <param name="count">The maximum number of rows to return.</param>
        public virtual ISqlStringBuilder Limit(int count)
        {
            _stringBuilder.AppendFormat(" LIMIT {0}", count);
            return this;
        }

		protected string GetSortOrder(SortOrder order)
		{
			switch (order)
			{
				case SortOrder.Unspecified:
					return "ASC";
				case SortOrder.Descending:
					return "DESC";
				case SortOrder.Ascending:
					return "ASC";
				default:
					return "ASC";
			}
		}

		/// <summary>
		/// Contains the Sql statement thus far for this
		/// SqlStringBuilder, same as StringBuilder
		/// </summary>
		protected StringBuilder Builder
		{
			get => _stringBuilder;
            set => _stringBuilder = value;
        }

		/// <summary>
		/// Contains the Sql statement thus far for this
		/// SqlStringBuilder, same as Builder
		/// </summary>
		protected StringBuilder StringBuilder
		{
			get => this._stringBuilder;
            set => _stringBuilder = value;
        }

    }
}
