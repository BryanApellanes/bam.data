/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Configuration;
using System.Data.Common;

namespace Bam.Data
{
    /// <summary>
    /// Resolves connection string requests to a sqlite database in the
    /// directory specified by the Directory property.
    /// </summary>
    public partial class SQLiteConnectionStringResolver: IConnectionStringResolver
    {
        public SQLiteConnectionStringResolver()
        {
            
        }

        static SQLiteConnectionStringResolver _instance = null!;
        public static SQLiteConnectionStringResolver Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new SQLiteConnectionStringResolver();
                }

                return _instance;
            }
        }

        /// <summary>
        /// Register the default SQLiteConnectionStringResolver instance as 
        /// a ConnectionStringResolver with the ConnectionStringResolvers static
		/// class
        /// </summary>
        public static void Register()
        {
            ConnectionStringResolvers.AddResolver(Instance);
        }

        /// <summary>
        /// The directory to create the database in
        /// </summary>
        public DirectoryInfo Directory
        {
            get;
            set;
        } = null!;
        Func<DirectoryInfo> _directoryResolver = null!;
        object _directoryResolverLock = new object();
        public Func<DirectoryInfo> DirectoryResolver
        {
            get
            {
                return _directoryResolverLock.DoubleCheckLock(ref _directoryResolver, () =>
                {
                    return () =>
                    {
                        DirectoryInfo dirInfo = new DirectoryInfo($".\\db\\{ApplicationNameProvider.Default.GetApplicationName()}");
                        return dirInfo;
                    };
                });
            }
            set
            {
                _directoryResolver = value;
            }
        }
        #region IConnectionStringResolver Members

        public ConnectionStringSettings Resolve(string connectionName)
        {
			string dbFile = GetDatabaseFilePath(connectionName);

            ConnectionStringSettings s = new ConnectionStringSettings
            {
                Name = connectionName,
                ProviderName = SQLiteRegistrar.SQLiteFactoryAssemblyQualifiedName(),
                ConnectionString = Bam.Data.SQLite.SQLiteDatabase.ConnectionStringFor(dbFile)
            };
            FileInfo dbFileInfo = new FileInfo(dbFile);
            if (!dbFileInfo.Directory!.Exists)
            {
                dbFileInfo.Directory!.Create();
            }
            return s;
        }

        public DbConnectionStringBuilder GetConnectionStringBuilder()
        {
            return new DbConnectionStringBuilder { ConnectionString = Resolve("Default")?.ConnectionString };
        }

		internal string GetDatabaseFilePath(string connectionName)
		{
			if (Directory == null)
			{
				Directory = DirectoryResolver();
			}
			string dbFile = Path.Combine(Directory.FullName, $"{connectionName}.sqlite");
			return dbFile;
		}

        #endregion
    }
}
