using Bam.Data;

namespace Bam.Data.Tests.Dao
{
    /// <summary>
    /// A projected Top for the bam.data#73 tests, written the way a consumer's partial adds one to a generated Dao.
    /// </summary>
    public partial class TestItem
    {
        public static TestItemCollection TopProjected(int count, WhereDelegate<TestItemColumns> where, OrderBy<TestItemColumns>? orderBy, IDatabase db, params string[] columns)
        {
            TestItemColumns c = new TestItemColumns();
            IQueryFilter filter = where(c);
            // SelectTop<T>(int, columns) is on QuerySet and SqlStringBuilder; IQuerySet gains it with bam.base.
            QuerySet query = (QuerySet)GetQuerySet(db);
            query.SelectTop<TestItem>(count, columns);
            query.Where(filter);
            if (orderBy != null)
            {
                query.OrderBy<TestItemColumns>(orderBy);
            }

            query.Execute(db);
            TestItemCollection results = query.Results.As<TestItemCollection>(0);
            results.Database = db;
            return results;
        }
    }
}
