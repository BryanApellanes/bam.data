/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data;
using System.Data.Common;
using Bam.DependencyInjection;
using Bam.Services;
using MySql.Data.MySqlClient;

namespace Bam.Data.MySql
{
    public class MySqlDatabase : Database, IHasConnectionStringResolver
    {
        /// <summary>
        /// How MySqlDatabase writes a column name in SQL: unquoted; MySQL rejects the base class's [Name] form. Every constructor sets it, so a database built from a
        /// connection string quotes columns the same way as one built from a server name (bam.data#83).
        /// </summary>
        public static readonly Func<ColumnAttribute, string> ProviderColumnNameProvider = c => c.Name;

        public MySqlDatabase()
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            ConnectionStringResolver = DefaultConnectionStringResolver.Instance;
            Register();
        }
        public MySqlDatabase(string serverName, string databaseName, MySqlCredentials credentials = null!, bool ssl = true)
            : this(serverName, databaseName, databaseName, credentials, ssl)
        {
        }

        public MySqlDatabase(string serverName, string databaseName, string connectionName, MySqlCredentials credentials = null!, bool ssl = true)
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            ConnectionStringResolver = new MySqlConnectionStringResolver(serverName, databaseName, credentials) { Ssl = ssl };            
            ConnectionName = connectionName;
            Register();
        }

        public MySqlDatabase(string connectionString, string connectionName = null!)
            : base(connectionString, connectionName)
        {
            ColumnNameProvider = ProviderColumnNameProvider;
            Register();
        }

        private void Register()
        {
            ServiceProvider = new DependencyProvider();
            ServiceProvider.Set<DbProviderFactory>(MySqlClientFactory.Instance);
            MySqlRegistrar.Register(this);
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
            set => _connectionString = value!;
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
    }
}
