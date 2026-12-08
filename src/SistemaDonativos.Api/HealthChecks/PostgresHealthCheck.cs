using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace apiDonativos.HealthChecks
{
    /// <summary>
    /// Verifica conectividad real y capacidad de respuesta contra PostgreSQL.
    /// </summary>
    public class PostgresHealthCheck : IHealthCheck
    {
        private readonly IConfiguration _configuration;

        public PostgresHealthCheck(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            var connectionString = _configuration.GetConnectionString("donativosCn");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return HealthCheckResult.Unhealthy("Cadena de conexión donativosCn no configurada");
            }

            try
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync(cancellationToken);

                await using var cmd = new NpgsqlCommand("SELECT 1", conn) { CommandTimeout = 3 };
                await cmd.ExecuteScalarAsync(cancellationToken);

                return HealthCheckResult.Healthy("Conexión a PostgreSQL operativa");
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("No se pudo conectar a PostgreSQL", ex);
            }
        }
    }
}
