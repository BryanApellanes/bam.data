/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data;
using System.Data.Common;
using Bam.DependencyInjection;
using Bam.Services;
using FirebirdSql.Data.FirebirdClient;

namespace Bam.Data.FirebirdSql
{
    public class FirebirdSqlDatabase : Database, IHasConnectionStringResolver
    {
        /// <summary>
        /// How FirebirdSqlDatabase writes a column name in SQL: double-quoted; Firebird rejects the base class's [Name] form. Every constructor sets it, so a database built from a
        /// connection string quotes columns the same way as one built from a server name (bam.data#83).
        /// </summary>
        public static readonly Func<ColumnAttribute, string> ProviderColumnNameProvider = c => "\"{0}\"".Format(c.Name);

        public FirebirdSqlDatabase()
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            ConnectionStringResolver = DefaultConnectionStringResolver.Instance;
            Register();
        }
        public FirebirdSqlDatabase(string serverName, string databaseName, FirebirdSqlCredentials credentials = null!)
            : this(serverName, databaseName, databaseName, credentials)
        { }

        public FirebirdSqlDatabase(string serverName, string databaseName, string connectionName, FirebirdSqlCredentials credentials = null!)
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            ConnectionStringResolver = new FirebirdSqlConnectionStringResolver(serverName, databaseName, credentials);
            ConnectionName = connectionName;
            Register();
        }

        public FirebirdSqlDatabase(string connectionString, string connectionName = null!)
            : base(connectionString, connectionName)
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            Register();
        }

        private void Register()
        {
            ServiceProvider = new DependencyProvider();
            ServiceProvider.Set<DbProviderFactory>(FirebirdClientFactory.Instance);
            FirebirdSqlRegistrar.Register(this);
            RegisterInfo(this);
        }

        public IConnectionStringResolver? ConnectionStringResolver
        {
            get;
            set;
        }

        string _connectionString = null!;
        public override string? ConnectionString
        {
            get
            {
                if (string.IsNullOrEmpty(_connectionString))
                {
                    _connectionString = ConnectionStringResolver?.Resolve(ConnectionName ?? string.Empty)?.ConnectionString!;
                }

                return _connectionString!;
            }
            set
            {
                _connectionString = value!;
            }
        }

        public override long? GetLongValue(string columnName, DataRow row)
        {
            object value = row[columnName];
            if (value is long || value is long?)
            {
                return (long?)value;
            }
            else if (value is int || value is int?)
            {
                int d = (int)value;
                return Convert.ToInt64(d);
            }
            return null;
        }

        /// <summary>
        /// Splits multi-statement SQL into individual statements, each run with the given parameters. Firebird's ADO.NET
        /// provider does not support executing multiple SQL statements in a single command.
        /// </summary>
        public override void ExecuteSql(string sqlStatement, System.Data.CommandType commandType, params DbParameter[] dbParameters)
        {
            if (commandType != System.Data.CommandType.Text)
            {
                base.ExecuteSql(sqlStatement, commandType, dbParameters);
                return;
            }
            foreach (string statement in sqlStatement.Split(new[] { ";\r\n", ";\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = statement.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    base.ExecuteSql(trimmed, commandType, dbParameters);
                }
            }
        }

        /// <summary>
        /// Overrides batch SQL execution to split multi-statement SQL into individual statements.
        /// Firebird's ADO.NET provider does not support executing multiple SQL statements in a single command.
        /// </summary>
        public override void ExecuteSql(ISqlStringBuilder builder, IParameterBuilder parameterBuilder)
        {
            string fullSql = builder.ToString();
            string[] statements = fullSql.Split(new[] { ";\r\n", ";\n" }, StringSplitOptions.RemoveEmptyEntries);
            using var conn = new FbConnection(ConnectionString);
            conn.Open();
            foreach (string stmt in statements)
            {
                string trimmed = stmt.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    try
                    {
                        using var cmd = new FbCommand(trimmed, conn);
                        cmd.ExecuteNonQuery();
                    }
                    catch (FbException ex) when (ToleratingErrors)
                    {
                        // Schema statements may fail if objects already exist: report the failure as every other
                        // provider does, then continue with the remaining statements.
                        OnCommandException(ex);
                    }
                }
            }
        }
    }
}
