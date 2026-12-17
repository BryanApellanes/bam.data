/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data.Common;
using MySql.Data.MySqlClient;

namespace Bam.Data
{
    public class MySqlParameterBuilder: ParameterBuilder
    {
        public override DbParameter BuildParameter(string name, object value)
        {
            return new MySqlParameter(EnsurePrefix(name, "@"), value ?? DBNull.Value);
        }
        public override DbParameter BuildParameter(IParameterInfo c)
        {
            // Bind SQL NULL explicitly, as the Npgsql and SQL Server builders do; this client also accepts a raw null (bam.data#84).
            return new MySqlParameter(string.Format("@{0}{1}", c.ColumnName, c.Number), c.Value ?? DBNull.Value);
        }
    }
}
