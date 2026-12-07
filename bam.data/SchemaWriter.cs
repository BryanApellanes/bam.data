/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Reflection;
using Bam.Logging;

namespace Bam.Data
{
    /// <summary>
    /// Abstract base class that generates SQL DDL statements for creating tables, foreign keys, and dropping schema objects.
    /// </summary>
    public abstract class SchemaWriter: SqlStringBuilder
    {
        /// <summary>
        /// Gets whether the column is a <c>VarChar</c> declared longer than the provider's largest bounded string
        /// (bam.generators#44). Writers render such a column as their unbounded text type, as they do <c>Text</c>,
        /// rather than emit DDL the database refuses; the column then holds at least the declared length but no longer
        /// enforces it.
        /// </summary>
        /// <param name="column">The column.</param>
        /// <param name="ceiling">The provider's largest bounded string length, in characters.</param>
        /// <returns>True when the declared length is over <paramref name="ceiling"/>.</returns>
        protected static bool IsVarCharOver(ColumnAttribute column, int ceiling)
        {
            return "varchar".Equals(column.DbDataType, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(column.MaxLength, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int length)
                && length > ceiling;
        }

        public SchemaWriter()
        {
            KeyColumnFormat = "{0} IDENTITY (1,1) PRIMARY KEY";
            AddForeignKeyColumnFormat = "ALTER TABLE {0} ADD CONSTRAINT {1} FOREIGN KEY ({2}) REFERENCES {3} ({4})";
            CreateTableFormat= "CREATE TABLE {0} ({1})"; 
            AddColumnFormat = "ALTER TABLE {0} ADD {1}";
        }

        /// <summary>
        /// Gets or sets the format string for adding a column to an existing table: <c>{0}</c> is the formatted table
        /// name and <c>{1}</c> the column definition from <see cref="GetColumnDefinition(ColumnAttribute)"/>. The
        /// default, <c>ALTER TABLE {0} ADD {1}</c>, is accepted by every supported provider.
        /// </summary>
        public string AddColumnFormat
        {
            get;
            protected set;
        }

        /// <summary>
        /// Gets or sets how the writer learns which columns a table already has (bam.data#61): given a table name, the
        /// names of its columns, or null when the table doesn't exist yet. When it's set, the schema script adds each
        /// declared column that an existing table lacks, after the tables are created and before foreign keys and
        /// indexes, so an index over a new column finds it. When it's null, the writer adds no columns.
        /// </summary>
        public Func<string, IReadOnlyCollection<string>?>? ExistingColumns
        {
            get;
            set;
        }

        readonly List<AddedColumn> _addedColumns = new List<AddedColumn>();
        /// <summary>
        /// Gets the columns this writer has written an add for, so the caller can check they exist once the script ran.
        /// </summary>
        public IReadOnlyList<AddedColumn> AddedColumns => _addedColumns;

        /// <summary>
        /// Event fired when drop operations are enabled on this SchemaWriter.
        /// </summary>
        public event SqlStringBuilderDelegate DropEnabled = null!;

        protected void OnDropEnabled()
        {
            if (DropEnabled != null)
            {
                DropEnabled(this);
            }
        }

        /// <summary>
        /// Gets or sets the format string for CREATE TABLE statements.
        /// </summary>
        public string CreateTableFormat
        {
            get;
            protected set;
        }

        /// <summary>
        /// Gets or sets the format string for key column definitions.
        /// </summary>
        public string KeyColumnFormat
        {
            get;
            protected set;
        }

        /// <summary>
        /// Gets or sets the format string for ALTER TABLE ADD FOREIGN KEY statements.
        /// </summary>
        public string AddForeignKeyColumnFormat
        {
            get;
            protected set;
        }

        bool _dropEnabled;
        /// <summary>
        /// Gets or sets a value indicating whether drop operations are enabled; fires DropEnabled event when set to true.
        /// </summary>
        public bool EnableDrop
        {
            get
            {
                return _dropEnabled;
            }
            set
            {
                _dropEnabled = value;
                if (_dropEnabled)
                {
                    OnDropEnabled();
                }
            }
        }

        /// <summary>
        /// Writes the sql script that will recreate the schema associated with the specified
        /// Dao type.  
        /// </summary>
        /// <typeparam name="T">The type to analyse</typeparam>
        /// <returns>False if the Assembly that the specified type 
        /// is defined in has already been analysed, true otherwise</returns>
        public bool WriteSchemaScript<T>() where T: Dao
        {
			return WriteSchemaScript(typeof(T));
        }

        /// <summary>
        /// Writes the SQL schema script for all tables associated with the specified type's connection name.
        /// </summary>
        /// <param name="type">The Dao type whose schema to generate.</param>
        /// <returns>True after the script is written.</returns>
        public bool WriteSchemaScript(Type type)
        {
            ForEachTable(type, this.WriteCreateTable);
            ForEachTable(type, this.WriteAddMissingColumns);
            this.WriteForeignKeys(type);
            ForEachTable(type, t => this.WriteCreateIndexes(t));
            return true;
        }

		/// <summary>
		/// Writes the SQL schema script for all types with a TableAttribute in the specified assembly.
		/// </summary>
		/// <param name="assembly">The assembly containing Dao types to generate schema for.</param>
		/// <returns>True after the script is written.</returns>
		public bool WriteSchemaScript(Assembly assembly)
		{
			ForEachTable(assembly, this.WriteCreateTable, t => t.HasCustomAttributeOfType<TableAttribute>());
			ForEachTable(assembly, this.WriteAddMissingColumns, t => t.HasCustomAttributeOfType<TableAttribute>());
			this.WriteForeignKeys(assembly, t => t.HasCustomAttributeOfType<TableAttribute>());
			ForEachTable(assembly, t => this.WriteCreateIndexes(t), t => t.HasCustomAttributeOfType<TableAttribute>());
			return true;
		}

        private void ForEachTable<T>(Action<Type> action) where T : Dao
        {
            Type type = typeof(T);
            ForEachTable(type, action);
        }

        private void ForEachTable(Type type, Action<Type> action)
        {
            string connectionName = Dao.ConnectionName(type);

			foreach (Type t in type.Assembly.GetTypes().Where(t => t.HasCustomAttributeOfType<TableAttribute>(false)))
			{
				if (Dao.ConnectionName(t).Equals(connectionName))
				{
					action(t);
					Go();
				}
			}
        }

		private void ForEachTable(Assembly assembly, Action<Type> action, Func<Type, bool> typePredicate)
		{
			foreach (Type t in assembly.GetTypes().Where(t => t.HasCustomAttributeOfType<TableAttribute>(false)))
			{
				if (typePredicate(t))
				{
					action(t);
					Go();
				}
			}
		}

        /// <summary>
        /// Writes a DROP TABLE script for the specified Dao type. Throws DropNotEnabledException if EnableDrop is false.
        /// </summary>
        /// <param name="daoType">The Dao type whose table to drop.</param>
        public void DropTable(Type daoType)
        {
            if (!this.EnableDrop)
            {
                throw new DropNotEnabledException();
            }

            WriteDropTable(daoType);
        }

        /// <summary>
        /// Write the necessary script to drop  
        /// all tables associated with the specified type
        /// T.  Throws a DropNotEnabledException if
        /// EnableDrop is false.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        public virtual void DropAllTables<T>() where T: Dao
        {
            if (!this.EnableDrop)
            {
                throw new DropNotEnabledException();
            }

            ForEachTable<T>(this.WriteDropForeignKeys);
            ForEachTable<T>(this.WriteDropTable);
        }

        protected virtual void WriteCreateTable(Type daoType)
        {
            ColumnAttribute[] columns = GetColumns(daoType);
            string columnDefinitions = GetColumnDefinitions(columns);
            WriteCreateTable(Dao.TableName(daoType), columnDefinitions);
        }

        /// <summary>
        /// Writes an add for each column the Dao type declares that its existing table lacks, as reported by
        /// <see cref="ExistingColumns"/> (bam.data#61). Writes nothing when <see cref="ExistingColumns"/> is null or
        /// the table doesn't exist yet, since its CREATE TABLE makes every column. Names compare without case, because
        /// providers fold unquoted names (Postgres to lower case, Oracle to upper). A missing key column is not added:
        /// a primary key can't be added to a table that has rows.
        /// </summary>
        /// <param name="daoType">The Dao type whose columns to add.</param>
        protected virtual void WriteAddMissingColumns(Type daoType)
        {
            if (ExistingColumns is null)
            {
                return;
            }

            string tableName = Dao.TableName(daoType);
            IReadOnlyCollection<string>? existing = ExistingColumns(tableName);
            if (existing is null)
            {
                return;
            }

            HashSet<string> existingNames = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            foreach (ColumnAttribute column in GetColumns(daoType))
            {
                if (column is KeyColumnAttribute || existingNames.Contains(column.Name))
                {
                    continue;
                }

                WriteAddColumn(tableName, column);
                Go();
                _addedColumns.Add(new AddedColumn(tableName, column.Name));
            }
        }

        /// <summary>
        /// Writes one statement that adds the specified column to an existing table, using <see cref="AddColumnFormat"/>.
        /// </summary>
        /// <param name="tableName">The table to add the column to.</param>
        /// <param name="column">The column to add.</param>
        public virtual void WriteAddColumn(string tableName, ColumnAttribute column)
        {
            Builder.AppendFormat(AddColumnFormat, TableNameFormatter(tableName), GetColumnDefinition(column));
        }

        /// <summary>
        /// Writes CREATE INDEX statements for every <see cref="IndexAttribute"/> declared on the
        /// specified Dao type (class-level composites) or its properties (single-column indexes,
        /// including <see cref="VectorIndexAttribute"/> specializations). Writes nothing when no
        /// declarations are present. Rendering dispatches per index to
        /// <see cref="WriteCreateIndex(IndexDefinition)"/>, which providers override for
        /// dialect-specific syntax.
        /// </summary>
        /// <param name="daoType">The Dao type whose index declarations to write.</param>
        /// <exception cref="InvalidOperationException">Thrown when a declaration is invalid; see <see cref="GetIndexDefinitions(Type)"/>.</exception>
        /// <exception cref="NotSupportedException">Thrown when a declared index requires options this writer does not support.</exception>
        public virtual SchemaWriter WriteCreateIndexes(Type daoType)
        {
            foreach (IndexDefinition index in GetIndexDefinitions(daoType))
            {
                WriteCreateIndex(index);
                Go();
            }
            return this;
        }

        /// <summary>
        /// Resolves the index declarations on the specified Dao type into provider-neutral
        /// definitions: class-level <see cref="IndexAttribute"/>s first (including declarations
        /// inherited from base classes), then property-level declarations using each property's
        /// <see cref="ColumnAttribute"/> column name.
        /// </summary>
        /// <param name="daoType">The Dao type whose index declarations to resolve.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a property-level index is declared on a property with no
        /// <see cref="ColumnAttribute"/>, when a class-level index names a column no
        /// property's <see cref="ColumnAttribute"/> declares, or when two declarations
        /// resolve to the same index name — on dialects whose DDL carries an existence guard
        /// a duplicate name would otherwise silently drop the later definition (losing, for
        /// example, its uniqueness) instead of failing.
        /// </exception>
        protected virtual IEnumerable<IndexDefinition> GetIndexDefinitions(Type daoType)
        {
            string tableName = Dao.TableName(daoType);
            List<IndexDefinition> definitions = new List<IndexDefinition>();
            HashSet<string> columnNames = new HashSet<string>(GetColumns(daoType).Select(column => column.Name));
            HashSet<string> indexNames = new HashSet<string>();
            foreach (IndexAttribute classIndex in daoType.GetCustomAttributes<IndexAttribute>(true))
            {
                IndexDefinition definition = classIndex.GetIndexDefinition(tableName);
                foreach (IndexColumn indexColumn in definition.Columns)
                {
                    if (!columnNames.Contains(indexColumn.ColumnName))
                    {
                        throw new InvalidOperationException($"The index {definition.Name} on {daoType.Name} names column {indexColumn.ColumnName}, but no property of {daoType.Name} declares a column by that name.");
                    }
                }
                AddIndexDefinition(definitions, indexNames, definition, daoType);
            }
            foreach (PropertyInfo property in daoType.GetProperties())
            {
                foreach (IndexAttribute propertyIndex in property.GetCustomAttributes<IndexAttribute>(true))
                {
                    if (!property.HasCustomAttributeOfType<ColumnAttribute>(out ColumnAttribute column))
                    {
                        throw new InvalidOperationException($"An index is declared on {daoType.Name}.{property.Name} but the property has no column attribute.");
                    }
                    AddIndexDefinition(definitions, indexNames, propertyIndex.GetIndexDefinition(tableName, column.Name), daoType);
                }
            }
            return definitions;
        }

        private static void AddIndexDefinition(List<IndexDefinition> definitions, HashSet<string> indexNames, IndexDefinition definition, Type daoType)
        {
            if (!indexNames.Add(definition.Name))
            {
                throw new InvalidOperationException($"Two index declarations on {daoType.Name} resolve to the same name {definition.Name}: set an explicit {nameof(IndexAttribute)}.{nameof(IndexAttribute.Name)} to disambiguate.");
            }
            definitions.Add(definition);
        }

        /// <summary>
        /// Writes one CREATE INDEX statement for the specified definition. This base
        /// implementation renders standard SQL —
        /// <c>CREATE [UNIQUE] INDEX {name} ON {table} ({column} [DESC], ...)</c> — with no
        /// existence guard, matching <see cref="CreateTableFormat"/>'s posture; providers whose
        /// dialect supports <c>IF NOT EXISTS</c> override <see cref="CreateIndexExistenceClause"/>.
        /// Definitions carrying access-method options are rejected; providers that support them
        /// (e.g. PostgreSQL) override this method.
        /// </summary>
        /// <param name="index">The index to write.</param>
        /// <exception cref="NotSupportedException">
        /// Thrown when the definition carries an access method, operator class, or storage
        /// parameters, which this writer does not support.
        /// </exception>
        protected virtual void WriteCreateIndex(IndexDefinition index)
        {
            if (index.HasAccessMethodOptions)
            {
                throw new NotSupportedException($"{this.GetType().Name} does not support index access-method options (access method, operator class, or storage parameters): declared by index {index.Name} on {index.TableName}.");
            }
            Builder.AppendFormat("CREATE {0}INDEX {1}{2} ON {3} ({4})",
                index.Unique ? "UNIQUE " : string.Empty,
                CreateIndexExistenceClause,
                index.Name,
                TableNameFormatter(index.TableName),
                GetIndexColumnList(index));
        }

        /// <summary>
        /// Gets the existence-guard clause rendered between <c>INDEX</c> and the index name.
        /// Empty in this base implementation; providers whose dialect supports it override to
        /// return <c>"IF NOT EXISTS "</c>.
        /// </summary>
        protected virtual string CreateIndexExistenceClause
        {
            get
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Renders the specified index's column list — each column formatted by
        /// <see cref="SqlStringBuilder.ColumnNameFormatter"/> with its sort-direction suffix.
        /// </summary>
        /// <param name="index">The index whose column list to render.</param>
        protected string GetIndexColumnList(IndexDefinition index)
        {
            return string.Join(", ", index.Columns.Select(column => $"{ColumnNameFormatter(column.ColumnName)}{GetSortOrderSuffix(column.Order)}"));
        }

        /// <summary>
        /// Gets the sort-direction suffix for the specified order: <c>" DESC"</c>, <c>" ASC"</c>,
        /// or the empty string for <see cref="SortOrder.Unspecified"/> (provider default).
        /// </summary>
        /// <param name="order">The sort direction.</param>
        protected static string GetSortOrderSuffix(SortOrder order)
        {
            switch (order)
            {
                case SortOrder.Descending:
                    return " DESC";
                case SortOrder.Ascending:
                    return " ASC";
                case SortOrder.Unspecified:
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Writes a CREATE TABLE statement with the specified table name and column definitions.
        /// </summary>
        /// <param name="tableName">The name of the table to create.</param>
        /// <param name="columnDefinitions">The column definition SQL string.</param>
        /// <param name="fks">Optional foreign key definitions.</param>
        public virtual void WriteCreateTable(string tableName, string columnDefinitions, dynamic[] fks = null!)
        {
            tableName = TableNameFormatter(tableName);
            Builder.AppendFormat(CreateTableFormat,
                tableName,
                columnDefinitions);
        }

        protected virtual string GetColumnDefinitions(ColumnAttribute[] columns)
        {
            return columns.ToDelimited(c =>
            {
                if (c is KeyColumnAttribute)
                {
                    return GetKeyColumnDefinition((KeyColumnAttribute)c);
                }
                else
                {
                    return GetColumnDefinition(c);
                }
            });
        }
        /// <summary>
        /// Gets the SQL column definition text for a primary key column.
        /// </summary>
        /// <param name="keyColumn">The key column attribute describing the primary key.</param>
        /// <returns>The SQL column definition string for the key column.</returns>
        public abstract string GetKeyColumnDefinition(KeyColumnAttribute keyColumn);

        /// <summary>
        /// Gets the text used to declare the specified column in a 
        /// create table sql statement.
        /// </summary>
        /// <param name="column"></param>
        /// <returns></returns>
        public abstract string GetColumnDefinition(ColumnAttribute column);

        /// <summary>
        /// Gets the rendered DEFAULT clause (leading space included) when the column attribute
        /// carries a default literal (see <see cref="IDefaultLiteralColumn"/>), or the empty
        /// string otherwise. Render the clause before any NOT NULL suffix — that ordering is
        /// valid on every supported provider.
        /// </summary>
        /// <param name="column">The column attribute to read the default from.</param>
        protected static string GetColumnDefaultClause(ColumnAttribute column)
        {
            if (column is IDefaultLiteralColumn defaultLiteralColumn)
            {
                return defaultLiteralColumn.GetDefaultClause();
            }
            return string.Empty;
        }
        
        protected virtual void WriteForeignKeys(Type daoType)
        {
            Args.ThrowIfNull(daoType, "daoType");
			string datasetName = Dao.ConnectionName(daoType);
            foreach (Type type in daoType.Assembly.GetTypes())
            {
                TableAttribute? tableAttr = null;
                if (type.HasCustomAttributeOfType<TableAttribute>(out tableAttr))
                {
                    if (Dao.ConnectionName(type).Equals(datasetName))
                    {
                        WriteAddForeignKey(type);
                    }
                }
            }
        }

		protected virtual void WriteForeignKeys(Assembly daoAssembly, Func<Type, bool> typePredicate = null!)
		{
			Args.ThrowIfNull(daoAssembly, "daoAssembly");
			typePredicate = typePredicate == null ? t => t.HasCustomAttributeOfType<TableAttribute>() : typePredicate;
			foreach (Type type in daoAssembly.GetTypes())
			{
				if (typePredicate(type))
				{
                    WriteAddForeignKey(type);
				}				
			}
		}

        protected virtual void WriteAddForeignKey(Type type)
        {
            ForeignKeyAttribute[] columns = GetForeignKeys(type);
            foreach (ForeignKeyAttribute fk in columns)
            {
                if (fk != null)
                {
                    WriteAddForeignKey(fk.Table, fk.ForeignKeyName, fk.Name, fk.ReferencedTable, fk.ReferencedKey);                    
                }
            }
        }

        /// <summary>
        /// Writes an ALTER TABLE ADD FOREIGN KEY constraint statement.
        /// </summary>
        /// <param name="tableName">The table containing the foreign key column.</param>
        /// <param name="nameOfReference">The constraint name.</param>
        /// <param name="nameOfColumn">The foreign key column name.</param>
        /// <param name="referencedTable">The referenced (parent) table name.</param>
        /// <param name="referencedKey">The referenced primary key column name.</param>
        public virtual void WriteAddForeignKey(string tableName, string nameOfReference, string nameOfColumn, string referencedTable, string referencedKey)
        {
            tableName = TableNameFormatter(tableName);
            referencedTable = TableNameFormatter(referencedTable);
            Builder.AppendFormat(AddForeignKeyColumnFormat, tableName, nameOfReference, nameOfColumn, referencedTable, referencedKey);
            Go();
        }

        protected virtual void WriteDropTable(Type daoType)
        {
            TableAttribute? attr = null;
            if (daoType.HasCustomAttributeOfType<TableAttribute>(out attr))
            {
                WriteDropTable(attr.TableName);
            }
        }

        /// <summary>
        /// Writes a conditional DROP TABLE statement for the specified table name.
        /// </summary>
        /// <param name="tableName">The name of the table to drop.</param>
        /// <returns>This SchemaWriter instance for method chaining.</returns>
        public virtual SchemaWriter WriteDropTable(string tableName)
        {
            Builder.AppendFormat("IF OBJECT_ID(N'dbo.{0}') IS NOT NULL\r\nBEGIN\r\nDROP TABLE [{0}]\r\nEND", tableName);
            Go();
            return this;
        }

        protected virtual void WriteDropForeignKeys(Type daoType)
        {
            TableAttribute? table = null;
            if (daoType.HasCustomAttributeOfType<TableAttribute>(out table))
            {
                PropertyInfo[] properties = daoType.GetProperties();
                foreach (PropertyInfo prop in properties)
                {
                    ForeignKeyAttribute? fk = null;
                    if (prop.HasCustomAttributeOfType<ForeignKeyAttribute>(out fk))
                    {
                        Builder.AppendFormat(@"
IF EXISTS (
    SELECT * 
        FROM SYS.FOREIGN_KEYS
            WHERE object_id = OBJECT_ID(N'dbo.{0}') 
            AND parent_object_id = OBJECT_ID(N'dbo.{1}')
)
    ALTER TABLE [{1}] DROP CONSTRAINT [{0}]", fk.ForeignKeyName, table.TableName);
                        Go();
                    }
                }
            }
        }       

        protected ColumnAttribute[] GetColumns(Type daoType)
        {
            Args.ThrowIfNull(daoType, "daoType");
            
            ColumnAttribute[] columns = Db.GetColumns(daoType);
            if (columns.FirstOrDefault(c => c is KeyColumnAttribute) == null)
            {
                ColumnAttribute? idColumn = columns.FirstOrDefault(c => c.Name.Equals("Id"));
                if (idColumn == null)
                {
                    Log.Warn("Specified dao type ({0}) has no KeyColumn specified and no 'Id' property", daoType.FullName!);
                }
                else
                {
                    columns = columns.Select(c => c == idColumn ? idColumn.CopyAs<KeyColumnAttribute>() : c).ToArray();
                }
            }
            return columns;
        }

        protected ForeignKeyAttribute[] GetForeignKeys(Type daoType)
        {
            return Db.GetForeignKeys(daoType);
        }
    }
}
