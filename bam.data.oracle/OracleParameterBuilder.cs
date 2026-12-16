/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data.Common;
using System.Data;
using Oracle.ManagedDataAccess.Client;

namespace Bam.Data
{
	public class OracleParameterBuilder : ParameterBuilder
    {
        public override DbParameter BuildParameter(string name, object value)
        {
            return new OracleParameter(EnsurePrefix(name, ":"), value ?? DBNull.Value);
        }
        public override DbParameter BuildParameter(IParameterInfo c)
        {
            string parameterName = string.Format(":{0}{1}", c.ColumnName, c.Number);
			object? value = c.Value;
            if (c.Value is bool b)
            {
                char val = b ? '1' : '0';
                value = val;
            }
            else if(c.Value is ulong || c.Value is uint)
            {
                value = Convert.ToDecimal(c.Value);
            }
            // A SQL NULL is DBNull.Value; a null Value means "not supplied" to ADO.NET providers (bam.data#84, as #81 for Npgsql).
            OracleParameter result = new OracleParameter(parameterName, value ?? DBNull.Value);
			if (c.Value is string)
			{				
				result.DbType = DbType.String;
			}
            return result;
        }

    }
}
