using System.Data;
using Bam.Data;

namespace Bam.Data.Tests.Dao
{
    /// <summary>
    /// A hand-written Dao with a Uuid, for the bam.data#73 tests: saving a Dao runs SetUuid, which must not mint a new
    /// Uuid for a stored row read without its Uuid column.
    /// </summary>
    [Table("ProjectionUuidItem", "BamDataTest")]
    public class ProjectionUuidItem : Bam.Data.Dao
    {
        public ProjectionUuidItem() : base()
        {
            this.SetKeyColumnName();
        }

        public ProjectionUuidItem(DataRow row) : base(row)
        {
            this.SetKeyColumnName();
        }

        [KeyColumn(Name = "Id", DbDataType = "BigInt", MaxLength = "19")]
        public ulong? Id
        {
            get => GetULongValue("Id");
            set => SetValue("Id", value!);
        }

        [Column(Name = "Uuid", DbDataType = "VarChar", MaxLength = "4000", AllowNull = false)]
        public string Uuid
        {
            get => GetStringValue("Uuid");
            set => SetValue("Uuid", value);
        }

        [Column(Name = "Name", DbDataType = "VarChar", MaxLength = "255", AllowNull = true)]
        public string? Name
        {
            get => GetStringValue("Name");
            set => SetValue("Name", value!);
        }

        [Column(Name = "Notes", DbDataType = "VarChar", MaxLength = "4000", AllowNull = true)]
        public string? Notes
        {
            get => GetStringValue("Notes");
            set => SetValue("Notes", value!);
        }

        public override IQueryFilter GetUniqueFilter() => new QueryFilter("Id") == GetDbId()!.Value;

        /// <summary>Reads the row named <paramref name="name"/>, with only <paramref name="columns"/> (all when none).</summary>
        public static ProjectionUuidItem Read(IDatabase db, string name, params string[] columns)
        {
            QuerySet query = (QuerySet)GetQuerySet(db);
            query.SelectTop<ProjectionUuidItem>(1, columns);
            query.Where(new QueryFilter("Name") == name);
            query.Execute(db);
            return new ProjectionUuidItem(query.Results[0].DataTable.Rows[0]) { Database = db };
        }
    }
}
