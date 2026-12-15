/*
	Copyright © Bryan Apellanes 2015  
*/

namespace Bam.Data
{
    /// <summary>
    /// Provides transaction-like behavior for Dao operations by tracking inserts, updates, and deletes
    /// and supporting rollback by undoing those operations.
    /// </summary>
    public class DaoTransaction: IDaoTransaction, IDisposable
    {
        /// <summary>
        /// Occurs after the transaction has been committed.
        /// </summary>
        public event EventHandler Committed = null!;

        /// <summary>
        /// Occurs after the transaction has been rolled back.
        /// </summary>
        public event EventHandler RolledBack = null!;

        /// <summary>
        /// Occurs when the transaction is disposed.
        /// </summary>
        public event EventHandler Disposed = null!;

        List<IDao> _toDelete = new List<IDao>();
        List<IDao> _toUndo = new List<IDao>();
        List<IDao> _toUndelete = new List<IDao>();

        /// <summary>
        /// Initializes a new instance of the <see cref="DaoTransaction"/> class, subscribing to Dao commit and delete events.
        /// </summary>
        /// <param name="database">The database to use for the transaction.</param>
        public DaoTransaction(IDatabase database)
        {
            this._db = new Database(database.ServiceProvider.Clone(), database.ConnectionString!, database.ConnectionName!);
            Dao.BeforeCommitAny += DaoBeforeCommitAny;
            Dao.BeforeDeleteAny += DaoBeforeDeleteAny;
        }

        protected void DaoBeforeCommitAny(IDatabase db, IDao dao)
        {
            if (db == this.Database)
            {
                if (dao.IsNew)
                {
                    _toDelete.Add(dao); // it's being inserted
                }
                else
                {
                    _toUndo.Add(dao); // it's being updated
                }
            }
        }

        /// <summary>
        /// Records a delete inside the transaction so a rollback can re-insert the row. A Dao read with
        /// some columns left out (bam.data#73) can't be re-inserted whole, so its delete is refused here,
        /// before the delete runs, rather than leaving a rollback that would fail partway.
        /// </summary>
        /// <exception cref="InvalidOperationException">The Dao is partially loaded.</exception>
        protected void DaoBeforeDeleteAny(IDatabase db, IDao dao)
        {
            if (db == this.Database)
            {
                if (dao is Dao partial && partial.IsPartiallyLoaded)
                {
                    throw new InvalidOperationException($"{dao.GetType().Name} was read with only some of its columns, so a transaction couldn't restore it if rolled back; read it with every column before deleting it in a transaction.");
                }

                _toUndelete.Add(dao); 
            }
        }

        IDatabase _db;

        /// <summary>
        /// Gets the database associated with this transaction.
        /// </summary>
        public IDatabase Database
        {
            get
            {
                return this._db;
            }
        }

        protected bool WasCommitted { get; set; }

        /// <summary>
        /// Commits the transaction, marking it as completed and preventing rollback on dispose.
        /// </summary>
        public void Commit()
        {
            WasCommitted = true;
            OnCommitted();
        }

        public void Rollback()
        {
            WasCommitted = false;
            foreach (Dao dao in this._toDelete)
            {
                dao.Delete();
            }
            foreach (Dao dao in this._toUndelete)
            {
                dao.Undelete();
            }
            foreach (Dao dao in this._toUndo)
            {
                dao.Undo();
            }

            OnRolledback();
        }

        private void OnCommitted()
        {
            if (Committed != null)
            {
                Committed(this, new EventArgs());
            }
        }

        private void OnRolledback()
        {
            if (RolledBack != null)
            {
                RolledBack(this, new EventArgs());
            }
        }

        private void OnDisposed()
        {
            if (Disposed != null)
            {
                Disposed(this, new EventArgs());
            }
        }

        #region IDisposable Members

        public void Dispose()
        {
            try
            {
                if (!WasCommitted)
                {
                    this.Rollback();
                }
            }
            finally
            {
                // Whatever a rollback throws, stop listening to every Dao and let Db.BeginTransaction restore the
                // connection's database, so one failed rollback doesn't leave the transaction's handlers and
                // database in place for the rest of the process.
                Dao.BeforeDeleteAny -= DaoBeforeDeleteAny;
                Dao.BeforeCommitAny -= DaoBeforeCommitAny;
                this.OnDisposed();
            }
        }

        #endregion
    }
}
