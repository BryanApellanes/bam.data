/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data.SQLite;
using System.Data.Common;
using System.Diagnostics;
using Bam.DependencyInjection;
using Bam.Services;

namespace Bam.Data.SQLite
{
    /// <summary>
    /// A SQLite database
    /// </summary>
    public class SQLiteDatabase : Database, IHasConnectionStringResolver
    {
        /// <summary>
        /// How long, in milliseconds, SQLite's busy handler waits per attempt for another connection's lock
        /// (bam.data#77). System.Data.SQLite retries on top of it, so this is not an overall ceiling: a read held off by a
        /// writer was observed to give up with "database is locked" only after about 30 s. Without it the provider's
        /// own retry gives up after roughly 0.5 s, so a read that overlaps a longer write fails.
        /// </summary>
        public const int BusyTimeoutMilliseconds = 5000;

        /// <summary>
        /// The connection string for the SQLite file at <paramref name="databaseFilePath"/>, the one source every
        /// bam.data SQLite connection string comes from, carrying <see cref="BusyTimeoutMilliseconds"/>.
        /// </summary>
        /// <param name="databaseFilePath">The database file's path.</param>
        /// <returns>The connection string.</returns>
        public static string ConnectionStringFor(string databaseFilePath) =>
            $"Data Source={databaseFilePath};Version=3;BusyTimeout={BusyTimeoutMilliseconds};";

        static SQLiteDatabase()
        {
            SQLiteVectorFunctions.EnsureRegistered(); // vec_distance_* for vector ordering (bam.data#6)
        }

        public SQLiteDatabase() : this(AppPaths.Data, "SQLiteDatabase")
        {
        }

        public SQLiteDatabase(string connectionName) : this(AppPaths.Data, connectionName)
        {
        }

        public SQLiteDatabase(FileInfo databaseFile)
        {
            _databaseFile = databaseFile;
            DirectoryInfo? directoryInfo = databaseFile.Directory;
            SetDirectory(directoryInfo!.FullName);
            ConnectionName = Path.GetFileNameWithoutExtension(databaseFile.FullName);
            Register();
        }
        
        /// <summary>
        /// Instantiate a new SQLiteDatabase instance where the database
        /// file is placed into the specified directoryPath using the
        /// specified connectionName as the file name
        /// </summary>
        /// <param name="directoryPath"></param>
        /// <param name="connectionName"></param>
        public SQLiteDatabase(string directoryPath, string connectionName)
            : base()
        {
            SetDirectory(directoryPath);
            ConnectionName = connectionName;
            Register();
        }

        /// <summary>
        /// A database on the file <paramref name="connectionString"/>'s <c>Data Source</c> names, keeping every option the
        /// string sets (bam.data#79). The data source becomes a full path, so <see cref="DatabaseFile"/> and the
        /// connection name the same file. When the string sets no <c>BusyTimeout</c>, <see cref="BusyTimeoutMilliseconds"/>
        /// is added, as <see cref="ConnectionStringFor"/> does.
        /// </summary>
        /// <param name="connectionString">A System.Data.SQLite connection string naming a database file.</param>
        /// <returns>The database.</returns>
        /// <exception cref="ArgumentException">The string is empty, names no data source, or names an in-memory or URI
        /// data source, which has no file for <see cref="DatabaseFile"/>.</exception>
        public static SQLiteDatabase FromConnectionString(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ArgumentException("A connection string is required.", nameof(connectionString));
            }

            SQLiteConnectionStringBuilder builder = new SQLiteConnectionStringBuilder(connectionString);
            string dataSource = builder.DataSource;
            if (string.IsNullOrWhiteSpace(dataSource))
            {
                throw new ArgumentException("The connection string names no Data Source.", nameof(connectionString));
            }
            if (dataSource.Trim().Equals(":memory:", StringComparison.OrdinalIgnoreCase) || dataSource.TrimStart().StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"The Data Source '{dataSource}' isn't a database file path.", nameof(connectionString));
            }

            FileInfo databaseFile = new FileInfo(dataSource);
            builder.DataSource = databaseFile.FullName;
            if (!builder.TryGetValue("BusyTimeout", out object? _))
            {
                builder.BusyTimeout = BusyTimeoutMilliseconds;
            }

            return new SQLiteDatabase(databaseFile)
            {
                ConnectionString = builder.ConnectionString
            };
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
                    _connectionString = ConnectionStringResolver?.Resolve(ConnectionName!).ConnectionString!;
                }

                return _connectionString!;
            }
            set => _connectionString = value!;
        }

        FileInfo _databaseFile = null!;
        public FileInfo DatabaseFile
        {
            get
            {
                if (_databaseFile == null)
                {
                    ConnectionStringResolver!.IsInstanceOfType<SQLiteConnectionStringResolver>("ConnectionStringResolver was not of the expected SQLiteConnectionStringResolver type");
                    _databaseFile = new FileInfo(((SQLiteConnectionStringResolver)ConnectionStringResolver!).GetDatabaseFilePath(ConnectionName!));
                }

                return _databaseFile;
            }
        }

        /// <summary>
        /// If true, causes a call to GC.Collect() when
        /// ReleaseConnection is called on this SQLiteDatabase instance.
        /// </summary>
        public bool GCOnRelease { get; set; }

        public override void ReleaseConnection(DbConnection conn)
        {
            ReleaseConnection(conn, GCOnRelease);
        }

        public void ReleaseConnection(DbConnection conn, bool gcCollect)
        {
            base.ReleaseConnection(conn);
            if (gcCollect)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        public void ReleaseAllConnections()
        {
            lock (connectionLock)
            {
                foreach (DbConnection conn in Connections)
                {
                    try
                    {
                        conn.Close();
                        conn.Dispose();
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"Exception releasing database connection: {ex.Message}");
                    }
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        public static SQLiteDatabase FromFile(string filePath)
        {
            return FromFile(new FileInfo(filePath));
        }

        /// <summary>
        /// A database on <paramref name="sqliteDatabaseFile"/>. <see cref="DatabaseFile"/> is that file and
        /// <see cref="Database.ConnectionName"/> its name without the extension (bam.data#80). The connection string comes
        /// from <see cref="ConnectionStringFor"/> on the file's full path, so a file whose extension isn't <c>.sqlite</c>
        /// still opens as itself.
        /// </summary>
        /// <param name="sqliteDatabaseFile">The database file.</param>
        /// <returns>The database.</returns>
        public static SQLiteDatabase FromFile(FileInfo sqliteDatabaseFile)
        {
            FileInfo databaseFile = new FileInfo(sqliteDatabaseFile.FullName);
            return new SQLiteDatabase(databaseFile)
            {
                ConnectionString = ConnectionStringFor(databaseFile.FullName)
            };
        }
        
        private void SetDirectory(string directoryPath)
        {
            DirectoryInfo directory = new DirectoryInfo(directoryPath);
            if (!directory.Exists)
            {
                directory.Create();
            }

            ConnectionStringResolver = new SQLiteConnectionStringResolver
            {
                Directory = directory
            };
        }

        private void Register()
        {            
            ServiceProvider = new DependencyProvider();
            ServiceProvider.Set<DbProviderFactory>(SQLiteFactory.Instance);
            SQLiteRegistrar.Register(this);
            RegisterInfo(this);
        }
    }
}
