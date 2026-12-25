global using SqlConnection = Npgsql.NpgsqlConnection;
global using SqlCommand = Npgsql.NpgsqlCommand;
global using SqlTransaction = Npgsql.NpgsqlTransaction;

using Npgsql;
using NpgsqlTypes;

namespace Solene.Data;

// Thin compatibility layer so the repositories keep their original shape while talking to PostgreSQL (Supabase).
public enum SqlDbType { Int, TinyInt, NVarChar, Decimal, Date, DateTime2 }

public sealed class SqlParameter : NpgsqlParameter
{
    public SqlParameter(string name, object? value) { ParameterName = name; Value = value ?? DBNull.Value; }
    public SqlParameter(string name, SqlDbType type)
    {
        ParameterName = name;
        NpgsqlDbType = type switch
        {
            SqlDbType.Int => NpgsqlTypes.NpgsqlDbType.Integer,
            SqlDbType.TinyInt => NpgsqlTypes.NpgsqlDbType.Smallint,
            SqlDbType.NVarChar => NpgsqlTypes.NpgsqlDbType.Varchar,
            SqlDbType.Decimal => NpgsqlTypes.NpgsqlDbType.Numeric,
            SqlDbType.Date => NpgsqlTypes.NpgsqlDbType.Date,
            _ => NpgsqlTypes.NpgsqlDbType.Timestamp
        };
    }
    public SqlParameter(string name, SqlDbType type, int size) : this(name, type) { Size = size; }
}

public static class PostgresErrors
{
    /// <summary>The custom error numbers (50001...) that the SQL functions raise, read from SQLSTATE.</summary>
    public static int Code(this PostgresException e) => int.TryParse(e.SqlState, out var n) ? n : 0;
}
