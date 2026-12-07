/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Reflection;
using Bam.Data.MySql;
using Bam.DependencyInjection;
using Bam.Services;

namespace Bam.Data
{
    public class MySqlSqlStringBuilder : SchemaWriter
    {
        public MySqlSqlStringBuilder()
            : base()
        {
            GoText = ";\r\n";
            CreateTableFormat = "CREATE TABLE {0} ({1})";
            AddForeignKeyColumnFormat = "ALTER TABLE {0} ADD CONSTRAINT {1} FOREIGN KEY ({2}) REFERENCES {3} ({4})";
            TableNameFormatter = (s) => "`{0}`".Format(s);
            ColumnNameFormatter = (s) => s;
        }

        protected override RowCapSyntax RowCap => RowCapSyntax.Limit;

        public override SqlStringBuilder Id(string idAs)
        {
            Builder.AppendFormat("{0}SELECT last_insert_id() AS {1}", this.GoText, idAs);
            return this;
        }

        public override void Reset()
        {
            base.Reset();
            this.GoText = ";\r\n";
        }

        public static void Register(DependencyProvider incubator)
        {
            MySqlSqlStringBuilder builder = new MySqlSqlStringBuilder();
            incubator.Set(typeof(SqlStringBuilder), builder);
            incubator.Set<SqlStringBuilder>(builder);
        }

        public override string GetKeyColumnDefinition(KeyColumnAttribute keyColumn)
        {
            return string.Format("{0} AUTO_INCREMENT PRIMARY KEY ", GetColumnDefinition(keyColumn));
        }

        /// <summary>
        /// The largest <c>VARCHAR(n)</c>, in characters, that fits MySQL's 65,535-byte limit in utf8mb4 (4 bytes a
        /// character). A longer VarChar is rendered as unbounded text (bam.generators#44).
        /// <para>
        /// 16383 is the limit for a single column only. MySQL's row limit is shared by every column in the row
        /// (<c>TEXT</c> and <c>BLOB</c> count 9 to 12 bytes), so a <c>VarChar</c> anywhere near this long fails with
        /// error 1118 ("Row size too large") in any table with other string columns; even five default
        /// <c>VarChar(4000)</c> columns exceed it. On MySQL, use unbounded <c>[TextColumn]</c> for long text.
        /// Row-size-aware promotion is tracked in bam.data#70.
        /// </para>
        /// </summary>
        public const int VarCharCeiling = 16383;

        public override string GetColumnDefinition(ColumnAttribute column)
        {
            if ("vector".Equals(column.DbDataType, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"{this.GetType().Name} does not support vector columns: declared as {column.Name}.");
            }
            if ("uuid[]".Equals(column.DbDataType, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"{this.GetType().Name} does not support uuid[] columns: declared as {column.Name}.");
            }
            if ("jsonb".Equals(column.DbDataType, StringComparison.OrdinalIgnoreCase))
            {
                // JSON columns require the parenthesized expression-default syntax (MySQL 8.0.13+);
                // a bare literal default on a JSON column is rejected by the server.
                string jsonDefault = string.Empty;
                if (column is IDefaultLiteralColumn defaultLiteralColumn && !string.IsNullOrEmpty(defaultLiteralColumn.DefaultLiteral))
                {
                    jsonDefault = string.Format(" DEFAULT ({0})", defaultLiteralColumn.DefaultLiteral);
                }
                return string.Format("{0} JSON{1}{2}", column.Name, jsonDefault, column.AllowNull ? "" : " NOT NULL");
            }
            string max = string.Format("({0})", column.MaxLength);
            string type = IsVarCharOver(column, VarCharCeiling) ? "text" : column.DbDataType.ToLowerInvariant();

            if (type.Equals("bigint") ||
                type.Equals("int") ||
                type.Equals("bit"))
            {
                type = "INT";
                max = "";
            }
            else if (type.Equals("decimal"))
            {
                max = string.Format("({0}, 2)", column.MaxLength);
            }
            else if (type.Equals("datetime"))
            {
                max = "(6)";
            }
            else if (type.Equals("varbinary"))
            {
                type = "BLOB";
                max = "";
            }
            else if (type.Equals("text"))
            {
                // unbounded text ([TextColumn], bam.generators#44); TEXT caps at 64 KB
                type = "LONGTEXT";
                max = "";
            }

            return string.Format("{0} {1}{2}{3}", column.Name, type, max, column.AllowNull ? "" : " NOT NULL");
        }

        public override SqlStringBuilder Where(IQueryFilter filter)
        {
            WhereFormat where = MySqlFormatProvider.GetWhereFormat(filter, StringBuilder, NextNumber);
            NextNumber = where.NextNumber;
            this.parameters.AddRange(where.Parameters);
            return this;
        }

        public override SqlStringBuilder Update(string tableName, params AssignValue[] values)
        {
            Builder.AppendFormat("UPDATE {0} ", TableNameFormatter(tableName));
            SetFormat set = MySqlFormatProvider.GetSetFormat(tableName, StringBuilder, NextNumber, values);
            NextNumber = set.NextNumber;
            this.parameters.AddRange(set.Parameters);
            return this;
        }

        protected override void WriteDropForeignKeys(Type daoType)
        {
            if (daoType.HasCustomAttributeOfType(out TableAttribute table))
            {
                PropertyInfo[] properties = daoType.GetProperties();
                foreach (PropertyInfo prop in properties)
                {
                    if (prop.HasCustomAttributeOfType(out ForeignKeyAttribute fk))
                    {
                        Builder.AppendFormat("ALTER TABLE `{0}` DROP FOREIGN KEY {1}", table.TableName, fk.ForeignKeyName);
                        Go();
                    }
                }
            }
        }

        public override SchemaWriter WriteDropTable(string tableName)
        {
            Builder.AppendFormat("DROP TABLE IF EXISTS `{0}`", tableName);
            Go();
            return this;
        }
    }
}
