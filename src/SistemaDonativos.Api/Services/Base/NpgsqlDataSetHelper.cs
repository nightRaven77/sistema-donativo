using Npgsql;
using NpgsqlTypes;
using System;
using System.Data;
using System.Threading.Tasks;

namespace apiDonativos.Services.Base
{
    /// <summary>
    /// Helper compartido para ejecutar consultas PostgreSQL con Npgsql y llenar un DataSet
    /// de forma asíncrona, sin restricciones implícitas de DataTable.Load.
    /// </summary>
    internal static class NpgsqlDataSetHelper
    {
        public static NpgsqlParameter Param(string name, NpgsqlDbType type, object value)
        {
            return new NpgsqlParameter(name, type)
            {
                Value = value ?? DBNull.Value
            };
        }

        public static async Task FillTableAsync(NpgsqlCommand command, DataSet dataSet)
        {
            using var reader = await command.ExecuteReaderAsync();
            do
            {
                if (reader.FieldCount == 0)
                {
                    continue;
                }

                var table = new DataTable();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    table.Columns.Add(reader.GetName(i), reader.GetFieldType(i));
                }

                while (await reader.ReadAsync())
                {
                    var values = new object[reader.FieldCount];
                    reader.GetValues(values);
                    table.Rows.Add(values);
                }

                dataSet.Tables.Add(table);
            }
            while (await reader.NextResultAsync());
        }
    }
}
