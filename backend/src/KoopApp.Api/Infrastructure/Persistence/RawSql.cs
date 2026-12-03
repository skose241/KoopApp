using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace KoopApp.Api.Infrastructure.Persistence;

/// <summary>
/// Tek ifadelik atomik SQL (UPSERT/UPDATE ... RETURNING) için küçük yardımcı. Sayaçlar "oku-artır-yaz" yerine veritabanında
/// artırılır: paralel isteklerde artışlar kaybolmasın ve eşzamanlılık istisnası (500) oluşmasın.
/// </summary>
// Neden EF'in SqlQuery'si değil: UPDATE/INSERT ... RETURNING üzerine EF bir SELECT sarmalayıcı kurmaya çalışabilir (compose).
// Doğrudan komut çalıştırmak bu belirsizliği ortadan kaldırır.
internal static class RawSql
{
    public static async Task<List<T>> QueryAsync<T>(
        DbContext db, string sql, Func<DbDataReader, T> map, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        var connection = db.Database.GetDbConnection();
        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            foreach (var (name, value) in parameters)
            {
                command.Parameters.Add(new NpgsqlParameter(name, value ?? DBNull.Value));
            }

            var result = new List<T>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(map(reader));
            }

            return result;
        }
        finally
        {
            if (!wasOpen)
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    public static async Task<int> ExecuteAsync(
        DbContext db, string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
        => (await QueryAsync(db, sql + " ", _ => 0, cancellationToken, parameters)).Count;
}
