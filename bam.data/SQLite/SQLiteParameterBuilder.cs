/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data;
using System.Data.Common;
using System.Data.SQLite;

namespace Bam.Data
{
    public class SQLiteParameterBuilder: ParameterBuilder
    {
        public override DbParameter BuildParameter(string name, object value)
        {
            if (value is Vector vector)
            {
                return BuildVectorParameter(EnsurePrefix(name, "@"), vector);
            }
            return new SQLiteParameter(EnsurePrefix(name, "@"), value);
        }

        public override DbParameter BuildParameter(IParameterInfo c)
        {
            string parameterName = $"@{c.ColumnName}{c.Number}";
            object? value = c.Value;
            if (value is DateTime || value is DateTime?)
            {
                value = new Instant((DateTime) value).ToDateTime();
            }
            else if (value is Vector vector)
            {
                return BuildVectorParameter(parameterName, vector);
            }

            SQLiteParameter result = new SQLiteParameter(parameterName, value);

            return result;
        }

        /// <summary>
        /// Binds a <see cref="Vector"/> as a BLOB in <see cref="VectorBlobEncoding"/>'s layout (bam.data#6).
        /// </summary>
        private static SQLiteParameter BuildVectorParameter(string parameterName, Vector vector)
        {
            return new SQLiteParameter(parameterName, DbType.Binary) { Value = VectorBlobEncoding.ToBlob(vector) };
        }
    }
}
