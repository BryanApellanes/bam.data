/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Data.Common;
using Npgsql;
using NpgsqlTypes;

namespace Bam.Data
{
    public class NpgsqlParameterBuilder: ParameterBuilder
    {
        public override DbParameter BuildParameter(string name, object value)
        {
            if (value is Vector vector)
            {
                return BuildVectorParameter(EnsurePrefix(name, ":"), vector);
            }
            if (value is Json json)
            {
                return BuildJsonParameter(EnsurePrefix(name, ":"), json);
            }
            return new NpgsqlParameter(EnsurePrefix(name, ":"), Unsigned(value) ?? DBNull.Value);
        }

        public override DbParameter BuildParameter(IParameterInfo c)
        {
            string parameterName = string.Format(":{0}{1}", c.ColumnName, c.Number);
            object? value = c.Value;
            if (value is DateTime || value is DateTime?)
            {
                value = new Instant((DateTime)value).ToDateTime();
            }
            else if (value is ulong || value is uint)
            {
                value = Unsigned(value);
            }
            else if (value is Vector vector)
            {
                return BuildVectorParameter(parameterName, vector);
            }
            else if (value is Json json)
            {
                return BuildJsonParameter(parameterName, json);
            }

            // Npgsql refuses a parameter whose Value is null and that has no type; a SQL NULL is DBNull.Value (bam.data#81).
            return new NpgsqlParameter(parameterName, value ?? DBNull.Value);
        }

        /// <summary>
        /// Binds an unsigned integer as <c>bigint</c> when it fits, the type bam.data gives key, foreign-key and mapped
        /// ulong columns on Postgres, so a comparison uses the column's index (bam.data#91). A <c>numeric</c> parameter
        /// makes Postgres compare <c>id::numeric</c>, which no index covers, so <c>WHERE Id = :p</c> or <c>Id &gt; :p</c>
        /// scanned the whole table. A ulong above <see cref="long.MaxValue"/> stays <c>numeric</c>: no <c>bigint</c> holds
        /// it, and comparing as <c>numeric</c> still gives the right answer. A plain ulong column's value has already been
        /// mapped to a long by <see cref="Dao.MapUlongToLong"/> before it gets here, so only raw key and foreign-key values
        /// arrive as ulong. Anything else is returned unchanged.
        /// </summary>
        /// <param name="value">The value to bind.</param>
        /// <returns>A long for a uint, or for a ulong up to <see cref="long.MaxValue"/>; a decimal for a larger ulong.</returns>
        private static object? Unsigned(object? value) => value switch
        {
            ulong unsigned when unsigned <= long.MaxValue => (long)unsigned,
            ulong unsigned => (decimal)unsigned,
            uint unsigned => (long)unsigned,
            _ => value,
        };

        /// <summary>
        /// Binds a vector as its pgvector text literal with an unknown parameter type so the
        /// server infers vector via the type's input function. A text-typed parameter would
        /// require an explicit cast at every use site; unknown-typed literals convert on both
        /// INSERT assignment and operator expressions.
        /// </summary>
        /// <param name="parameterName">The prefixed parameter name.</param>
        /// <param name="vector">The vector value to bind.</param>
        private static NpgsqlParameter BuildVectorParameter(string parameterName, Vector vector)
        {
            return new NpgsqlParameter(parameterName, NpgsqlDbType.Unknown)
            {
                Value = vector.ToString()
            };
        }

        /// <summary>
        /// Binds a JSON value as a jsonb-typed parameter carrying the raw JSON text. Typing the
        /// parameter in the driver removes the need for explicit ::jsonb casts in SQL text on
        /// both INSERT assignment and expression use.
        /// </summary>
        /// <param name="parameterName">The prefixed parameter name.</param>
        /// <param name="json">The JSON value to bind.</param>
        private static NpgsqlParameter BuildJsonParameter(string parameterName, Json json)
        {
            return new NpgsqlParameter(parameterName, NpgsqlDbType.Jsonb)
            {
                Value = json.ToString()
            };
        }
    }
}
