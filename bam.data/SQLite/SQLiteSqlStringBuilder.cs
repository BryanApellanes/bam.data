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
                throw new NotSupportedException($"{this.GetType().Name} does not support vector columns: declared as {column.Name}.");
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
