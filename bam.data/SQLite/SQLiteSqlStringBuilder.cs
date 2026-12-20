/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Reflection;
using Bam.DependencyInjection;
using Bam.Services;

namespace Bam.Data
{
    public class SQLiteSqlStringBuilder: SchemaWriter
    {
        public SQLiteSqlStringBuilder()
        {
            KeyColumnFormat = "{0} PRIMARY KEY AUTOINCREMENT";
        }

        protected override RowCapSyntax RowCap => RowCapSyntax.Limit;

        public static void Register(DependencyProvider incubator)
        {
            incubator.Set<SqlStringBuilder>(new SQLiteSqlStringBuilder());

            SQLiteSqlStringBuilder builder = new SQLiteSqlStringBuilder();
            incubator.Set<SQLiteSqlStringBuilder>(builder);
        }

        protected override void WriteCreateTable(Type daoType)
        {
            ColumnAttribute[] columns = GetColumns(daoType);           
            string tableName = Dao.TableName(daoType);
            string columnDefinitions = GetColumnDefinitions(columns);
            WriteCreateTable(tableName, columnDefinitions, GetForeignKeys(daoType));
            // an existing table's missing vector columns are recorded when WriteAddMissingColumns adds them
            IReadOnlyCollection<string>? existing = ExistingColumns?.Invoke(tableName);
            HashSet<string>? existingNames = existing == null ? null : new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            foreach (ColumnAttribute vectorColumn in columns.Where(IsVectorColumn))
            {
                if (existingNames == null || existingNames.Contains(vectorColumn.Name))
                {
                    WriteVectorWidths(tableName, vectorColumn);
                }
            }
        }

        /// <summary>
        /// Writes the statements that record a vector column's width and, for an open width, enforce it
        /// (<see cref="SQLiteVectorWidths"/>, bam.data#6).
        /// </summary>
        /// <param name="tableName">The table holding the vector column.</param>
        /// <param name="column">The vector column: a <see cref="VectorColumnAttribute"/>, or a generated
        /// <c>[Column(DbDataType="vector", MaxLength="n")]</c>, whose empty MaxLength is an open width.</param>
        protected virtual void WriteVectorWidths(string tableName, ColumnAttribute column)
        {
            foreach (string statement in SQLiteVectorWidths.GetStatements(tableName, column.Name, GetVectorDimensions(column)))
            {
                Builder.Append(statement);
                Go();
            }
        }

        public override void WriteCreateTable(string tableName, string columnDefinitions, dynamic[] fks)
        {
            fks = fks ?? new dynamic[] { };
            Builder.AppendFormat("CREATE TABLE [{0}] ({1}{2}{3})",
                            tableName,
                            columnDefinitions,
                            fks.Length > 0 ? "," : "",
                            fks.ToDelimited(f =>
                            {
                                return string.Format("FOREIGN KEY({0}) REFERENCES [{1}]({2})", f.Name, f.ReferencedTable, f.ReferencedKey);
                            }));
            Go();
        }


        /// <summary>
        /// Writes one statement that adds the specified column to an existing table. A <see cref="ForeignKeyAttribute"/>
        /// column carries its reference inline (<c>REFERENCES [table](key)</c>), the same reference
        /// <see cref="WriteCreateTable(string, string, dynamic[])"/> writes, because SQLite can't add a foreign key to an
        /// existing table any other way (bam.data#63). SQLite accepts the inline reference only when the column's default
        /// is NULL while foreign keys are enforced; a generated foreign key column has no default.
        /// </summary>
        /// <param name="tableName">The table to add the column to.</param>
        /// <param name="column">The column to add.</param>
        public override void WriteAddColumn(string tableName, ColumnAttribute column)
        {
            string definition = GetColumnDefinition(column);
            if (column is ForeignKeyAttribute foreignKey && !string.IsNullOrWhiteSpace(foreignKey.ReferencedTable) && !string.IsNullOrWhiteSpace(foreignKey.ReferencedKey))
            {
                definition = string.Format("{0} REFERENCES [{1}]({2})", definition, foreignKey.ReferencedTable, foreignKey.ReferencedKey);
            }
            Builder.AppendFormat(AddColumnFormat, TableNameFormatter(tableName), definition);
            if (IsVectorColumn(column))
            {
                Go();
                WriteVectorWidths(tableName, column);
            }
        }

        protected override void WriteForeignKeys(Type daoType)
        {
            // empty implementation
            // SQLite can't alter a table to add foreign keys; an added foreign key column carries its reference inline (WriteAddColumn)
        }

        protected override void WriteDropForeignKeys(Type daoType)
        {
            // empty implementation
            // SQLite drops Foreign keys implicitly when dropping tables
        }

		protected override void WriteForeignKeys(Assembly daoAssembly, Func<Type, bool> typePredicate = null!)
		{
			// empty implementation 
			// SQLite can't alter a table to add foreign keys
		}
        public override void WriteAddForeignKey(string tableName, string nameOfReference, string nameOfColumn, string referencedTable, string referencedKey)
        {
            // empty implementation
            // SQLite can't alter a table to add foreign keys
        }

        public override SchemaWriter WriteDropTable(string tableName)
        {
            Builder.AppendFormat("DROP TABLE IF EXISTS {0}", tableName);
            Go();
            // the table's triggers go with it; its recorded vector widths don't (bam.data#6)
            foreach (string statement in SQLiteVectorWidths.GetDropStatements(tableName))
            {
                Builder.Append(statement);
                Go();
            }
            return this;
        }

        public override SqlStringBuilder Id(string idAs)
        {
            StringBuilder.AppendFormat("{0}SELECT last_insert_rowid() AS {1}", this.GoText, idAs);
            return this;
        }

        public override string GetKeyColumnDefinition(KeyColumnAttribute keyColumn)
        {
            return string.Format(KeyColumnFormat, string.Format("{0} INTEGER", keyColumn.Name));
        }

        public override string GetColumnDefinition(ColumnAttribute column)
        {
            string type = column.DbDataType;
            if ("vector".Equals(type, StringComparison.OrdinalIgnoreCase))
            {
                return GetVectorColumnDefinition(column);
            }
            if ("uuid[]".Equals(type, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"{this.GetType().Name} does not support uuid[] columns: declared as {column.Name}.");
            }
            if ("text".Equals(type, StringComparison.OrdinalIgnoreCase))
            {
                type = "TEXT"; // unbounded text ([TextColumn], bam.generators#44)
            }
            if ("jsonb".Equals(type, StringComparison.OrdinalIgnoreCase))
            {
                type = "TEXT"; // storage/retrieval degrade only - no JSON querying
            }
            if (type.Equals("Bit"))
            {
                type = "INTEGER"; // sqlite doesn't have a separate Bit/bool
            }
            return string.Format("\"{0}\" {1}{2}{3}", column.Name, type, GetColumnDefaultClause(column), column.AllowNull ? "" : " NOT NULL");
        }

        /// <summary>
        /// Renders a vector column as a BLOB of little-endian float32 components (<see cref="VectorBlobEncoding"/>,
        /// bam.data#6). A fixed width adds a CHECK that the value is a BLOB of that length, so SQLite itself refuses a
        /// value of the wrong width or type; an open width (<see cref="VectorColumnAttribute.IsOpenWidth"/>) adds none.
        /// </summary>
        /// <param name="column">The vector column.</param>
        /// <returns>The column definition.</returns>
        protected virtual string GetVectorColumnDefinition(ColumnAttribute column)
        {
            int dimensions = GetVectorDimensions(column);
            string check = dimensions > 0
                ? string.Format(" CHECK (\"{0}\" IS NULL OR (typeof(\"{0}\") = 'blob' AND length(\"{0}\") = {1}))", column.Name, dimensions * VectorBlobEncoding.BytesPerComponent)
                : string.Empty;
            return string.Format("\"{0}\" BLOB{1}{2}", column.Name, column.AllowNull ? "" : " NOT NULL", check);
        }

        /// <summary>
        /// Whether <paramref name="column"/> is a vector column, declared either way: <see cref="VectorColumnAttribute"/>
        /// or a generated <c>[Column(DbDataType="vector")]</c>.
        /// </summary>
        private static bool IsVectorColumn(ColumnAttribute column)
        {
            return column is VectorColumnAttribute || "vector".Equals(column.DbDataType, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A vector column's declared width, or 0 for an open width (a generated column with no <c>MaxLength</c>).
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a generated column's <c>MaxLength</c> is set but isn't a
        /// positive whole number, rather than reading it as an open width.</exception>
        private static int GetVectorDimensions(ColumnAttribute column)
        {
            if (column is VectorColumnAttribute vectorColumn)
            {
                return vectorColumn.Dimensions;
            }
            if (string.IsNullOrEmpty(column.MaxLength))
            {
                return 0;
            }
            if (int.TryParse(column.MaxLength, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int dimensions) && dimensions > 0)
            {
                return dimensions;
            }
            throw new ArgumentException($"Vector column {column.Name} has MaxLength \"{column.MaxLength}\"; a vector width is a positive whole number, or empty for an open width.", nameof(column));
        }

        /// <summary>
        /// Orders results nearest first by the SQL distance function for <paramref name="distance"/>
        /// (<see cref="SQLiteVectorFunctions"/>), with rows that have no vector last. The query vector joins the
        /// parameter list and binds as a BLOB.
        /// </summary>
        /// <param name="columnName">The vector column to measure distance against.</param>
        /// <param name="value">The query vector.</param>
        /// <param name="distance">The distance semantics to order by.</param>
        /// <exception cref="NotSupportedException">Thrown for <see cref="VectorDistance.InnerProduct"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the query vector has a NaN or infinite component, or is all zeros under
        /// <see cref="VectorDistance.Cosine"/>: every row's distance would be NULL, so the order would be arbitrary.
        /// </exception>
        public override ISqlStringBuilder OrderByNearest(string columnName, Vector value, VectorDistance distance)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Values.Any(component => !float.IsFinite(component)))
            {
                throw new ArgumentException($"A query vector for {columnName} must have finite components; this one has NaN or infinity, so no row would have a distance.", nameof(value));
            }
            if (distance == VectorDistance.Cosine && value.Values.All(component => component == 0f))
            {
                throw new ArgumentException($"A cosine query vector for {columnName} can't be all zeros: a zero vector has no direction, so no row would have a distance.", nameof(value));
            }
            VectorDistanceFunctionOrdering ordering = new VectorDistanceFunctionOrdering(columnName, SQLiteVectorFunctions.FunctionNameFor(distance), value, distance)
            {
                ColumnNameFormatter = this.ColumnNameFormatter
            };
            NextNumber = ordering.SetNumber(NextNumber);
            this.parameters.Add(ordering);
            Builder.AppendFormat("ORDER BY {0}", ordering.ToString());
            return this;
        }

        /// <summary>
        /// Leaves out vector indexes (<see cref="VectorIndexAttribute"/>): SQLite ranks by scanning with
        /// <see cref="SQLiteVectorFunctions"/>, so there is no approximate index to build (bam.data#6). Every other
        /// declared index is written as usual.
        /// </summary>
        /// <param name="daoType">The Dao type whose index declarations to resolve.</param>
        protected override IEnumerable<IndexDefinition> GetIndexDefinitions(Type daoType)
        {
            return base.GetIndexDefinitions(daoType).Where(index => !IsVectorIndex(index));
        }

        private static bool IsVectorIndex(IndexDefinition index)
        {
            return index.OperatorClass is not null && index.OperatorClass.StartsWith("vector_", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the existence-guard clause for index DDL. SQLite supports
        /// <c>CREATE INDEX IF NOT EXISTS</c>, so index creation is idempotent here.
        /// </summary>
        protected override string CreateIndexExistenceClause
        {
            get
            {
                return "IF NOT EXISTS ";
            }
        }
    }
}
