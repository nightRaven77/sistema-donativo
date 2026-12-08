using apiDonativos.Models.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using System;
using System.Threading.Tasks;

namespace apiDonativos.Services
{
    public interface IUsuario
    {
        Task<RegistrarUsuarioResponse> RegistrarAsync(RegistrarUsuarioRequest request);
    }

    public class UsuarioService : IUsuario
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<UsuarioService> _logger;

        public UsuarioService(ApplicationDbContext context, ILogger<UsuarioService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<RegistrarUsuarioResponse> RegistrarAsync(RegistrarUsuarioRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request), "La solicitud no puede ser nula");

            if (string.IsNullOrWhiteSpace(request.usuario) || string.IsNullOrWhiteSpace(request.password))
                throw new ArgumentException("Usuario y contraseña son requeridos");

            _logger.LogInformation(
                "Iniciando registro de usuario. Usuario: {Username}, Centro: {CentroId}",
                request.usuario,
                request.centroID
            );

            try
            {
                var connectionString = _context.Database.GetConnectionString()
                    ?? throw new InvalidOperationException("Cadena de conexión no configurada");

                using (var connection = new NpgsqlConnection(connectionString))
                {
                    await connection.OpenAsync();

                    // Verificar si el usuario ya existe
                    const string existsQuery = "SELECT 1 FROM usuarios WHERE LOWER(usuario) = LOWER(@usuario) LIMIT 1;";
                    using (var existsCmd = new NpgsqlCommand(existsQuery, connection))
                    {
                        existsCmd.Parameters.Add(new NpgsqlParameter("@usuario", NpgsqlDbType.Varchar) { Value = request.usuario });
                        var exists = await existsCmd.ExecuteScalarAsync();
                        if (exists != null)
                        {
                            _logger.LogWarning(
                                "Registro fallido. Usuario: {Username}, Mensaje: El usuario ya existe",
                                request.usuario
                            );

                            return new RegistrarUsuarioResponse
                            {
                                exito = false,
                                mensaje = "El usuario ya existe"
                            };
                        }
                    }

                    byte[] salt = PasswordHashHelper.GenerateSalt();
                    byte[] hash = PasswordHashHelper.ComputeLegacyCompatibleHash(request.password, salt);

                    const string insertQuery = @"
                        INSERT INTO usuarios (
                            usuario, passwordhash, passwordsalt, centroacopio, id_almacen,
                            activo, nombrecompleto, correoelectronico, telefono
                        )
                        VALUES (
                            @usuario, @passwordhash, @passwordsalt, @centroAcopio, @centroID,
                            TRUE, @nombreCompleto, @correoElectronico, @telefono
                        )
                        RETURNING id_usuario;";

                    using (var insertCmd = new NpgsqlCommand(insertQuery, connection))
                    {
                        insertCmd.Parameters.Add(new NpgsqlParameter("@usuario", NpgsqlDbType.Varchar) { Value = request.usuario });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@passwordhash", NpgsqlDbType.Bytea) { Value = hash });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@passwordsalt", NpgsqlDbType.Bytea) { Value = salt });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@centroAcopio", NpgsqlDbType.Varchar) { Value = (object)request.centroAcopio ?? DBNull.Value });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@centroID", NpgsqlDbType.Integer) { Value = request.centroID });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@nombreCompleto", NpgsqlDbType.Varchar) { Value = (object)request.nombreCompleto ?? DBNull.Value });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@correoElectronico", NpgsqlDbType.Varchar) { Value = (object)request.correoElectronico ?? DBNull.Value });
                        insertCmd.Parameters.Add(new NpgsqlParameter("@telefono", NpgsqlDbType.Varchar) { Value = (object)request.telefono ?? DBNull.Value });

                        var result = await insertCmd.ExecuteScalarAsync();
                        int newUserId = Convert.ToInt32(result);

                        _logger.LogInformation(
                            "Usuario registrado exitosamente. Usuario: {Username}, ID: {UserId}",
                            request.usuario,
                            newUserId
                        );

                        return new RegistrarUsuarioResponse
                        {
                            exito = true,
                            mensaje = "Usuario registrado correctamente",
                            idUsuario = newUserId
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error al registrar usuario. Usuario: {Username}",
                    request.usuario
                );

                return new RegistrarUsuarioResponse
                {
                    exito = false,
                    mensaje = "Error al registrar usuario"
                };
            }
        }
    }
}
