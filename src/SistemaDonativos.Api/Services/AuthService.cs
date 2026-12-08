using apiDonativos.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using NpgsqlTypes;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace apiDonativos.Services
{
    public interface IAuthService
    {
        string GenerateToken(string username, int bodegaID, int id_usuario);
        Task<AuthResult> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken = default);
        AuthResult ValidateCredentials(string username, string password);
    }

    public class AuthResult
    {
        public bool IsSuccess { get; set; }
        public int UserId { get; set; }
        public string CentroAcopio { get; set; }
        public int CentroId { get; set; }
        public string nombreCompleto { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class AuthService : IAuthService, IDisposable
    {
        private readonly IConfiguration _configuration;
        private readonly string _contentRoot;
        private readonly RSA _privateRsa;
        private readonly SigningCredentials _signingCredentials;
        private readonly ILogger<AuthService> _logger;

        public AuthService(IConfiguration configuration, ILogger<AuthService> logger)
        {
            _configuration = configuration;
            _contentRoot = configuration.GetValue<string>(WebHostDefaults.ContentRootKey);
            _logger = logger;
            _privateRsa = LoadPrivateKey();
            var privateKey = new RsaSecurityKey(_privateRsa);
            _signingCredentials = new SigningCredentials(privateKey, SecurityAlgorithms.RsaSha256);
        }

        private RSA LoadPrivateKey()
        {
            RSA privateRsa = RSA.Create();
            string configuredPath = _configuration["Jwt:Asymmetric:PrivateKey"] ?? "/app/jwt-keys/donativoPrivada.der";
            string privateKeyPath = Path.Combine(_contentRoot, configuredPath);

            if (!File.Exists(privateKeyPath))
            {
                throw new FileNotFoundException(
                    $"Clave privada RSA no encontrada en '{privateKeyPath}'. " +
                    "Ejecuta './scripts/generate-jwt-keys.sh' o configura 'Jwt__Asymmetric__PrivateKey'.");
            }

            privateRsa.ImportRSAPrivateKey(
                source: File.ReadAllBytes(privateKeyPath),
                bytesRead: out int _
            );

            return privateRsa;
        }

        public string GenerateToken(string username, int bodegaID, int id_usuario)
        {
            _logger.LogInformation(
                "Generando token JWT. Usuario: {Username}, BodegaID: {BodegaId}, UserId: {UserId}",
                username,
                bodegaID,
                id_usuario
            );

            try
            {
                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.Name, username),
                    new Claim("BodegaID", bodegaID.ToString()),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                    new Claim("id_usuario", id_usuario.ToString())
                };

                var token = new JwtSecurityToken(
                    issuer: "Sistema-Donativos",
                    audience: "Centro-acopio",
                    claims: claims,
                    expires: DateTime.UtcNow.AddHours(10),
                    signingCredentials: _signingCredentials
                );

                _logger.LogInformation("Token JWT generado exitosamente para usuario: {Username}", username);

                return new JwtSecurityTokenHandler().WriteToken(token);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error al generar token JWT. Usuario: {Username}",
                    username
                );

                throw new Exception("Error al generar el token de autenticación", ex);
            }
        }

        public void Dispose()
        {
            _privateRsa?.Dispose();
        }

        public async Task<AuthResult> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            _logger.LogInformation(
                "Intentando validar credenciales de forma asíncrona. Usuario: {Username}",
                username
            );

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogWarning("Intento de login con credenciales vacías");

                return new AuthResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Usuario y contraseña son requeridos"
                };
            }

            try
            {
                const string query = @"
                    SELECT
                        u.id_usuario,
                        u.passwordhash,
                        u.passwordsalt,
                        a.nombre AS centro_acopio,
                        a.id_almacen AS centro_id,
                        u.nombrecompleto AS nombre_completo
                    FROM usuarios u
                    INNER JOIN almacenes a ON u.id_almacen = a.id_almacen
                    WHERE LOWER(u.usuario) = LOWER(@usuario)
                      AND u.activo = TRUE
                    LIMIT 1;";

                using (var connection = new NpgsqlConnection(_configuration["ConnectionStrings:donativosCn"]))
                {
                    await connection.OpenAsync(cancellationToken);

                    using (var command = new NpgsqlCommand(query, connection))
                    {
                        command.Parameters.Add(new NpgsqlParameter("@usuario", NpgsqlDbType.Varchar) { Value = username });

                        using (var dataReader = await command.ExecuteReaderAsync(cancellationToken))
                        {
                            if (!await dataReader.ReadAsync(cancellationToken))
                            {
                                _logger.LogWarning(
                                    "Intento de login fallido. Usuario no encontrado o inactivo: {Username}",
                                    username
                                );

                                return new AuthResult
                                {
                                    IsSuccess = false,
                                    ErrorMessage = "Usuario o contraseña incorrectos"
                                };
                            }

                            var storedHash = dataReader["passwordhash"] as byte[];
                            var storedSalt = dataReader["passwordsalt"] as byte[];

                            if (!PasswordHashHelper.VerifyPassword(password, storedSalt, storedHash))
                            {
                                _logger.LogWarning(
                                    "Credenciales no válidas. Usuario: {Username}",
                                    username
                                );

                                return new AuthResult
                                {
                                    IsSuccess = false,
                                    ErrorMessage = "Credenciales no válidas"
                                };
                            }

                            int userId = Convert.ToInt32(dataReader["id_usuario"]);
                            string centroAcopio = dataReader["centro_acopio"]?.ToString() ?? string.Empty;
                            int centroId = Convert.ToInt32(dataReader["centro_id"]);
                            string nombreCompleto = dataReader["nombre_completo"]?.ToString() ?? string.Empty;

                            if (string.IsNullOrWhiteSpace(centroAcopio) || centroId <= 0)
                            {
                                _logger.LogError(
                                    "Usuario autenticado pero datos de centro inválidos. UserId: {UserId}",
                                    userId
                                );

                                return new AuthResult
                                {
                                    IsSuccess = false,
                                    ErrorMessage = "Datos del centro de acopio inválidos"
                                };
                            }

                            _logger.LogInformation(
                                "Login exitoso. Usuario: {Username}, UserId: {UserId}, Centro: {CentroId}",
                                username,
                                userId,
                                centroId
                            );

                            return new AuthResult
                            {
                                IsSuccess = true,
                                UserId = userId,
                                CentroAcopio = centroAcopio,
                                CentroId = centroId,
                                nombreCompleto = nombreCompleto
                            };
                        }
                    }
                }
            }
            catch (NpgsqlException pgEx)
            {
                _logger.LogError(
                    pgEx,
                    "Error de base de datos en validación de credenciales. Usuario: {Username}",
                    username
                );

                return new AuthResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Error al conectar con la base de datos"
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error inesperado en validación. Usuario: {Username}",
                    username
                );

                return new AuthResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Error inesperado durante la validación"
                };
            }
        }

        public AuthResult ValidateCredentials(string username, string password)
        {
            return ValidateCredentialsAsync(username, password).GetAwaiter().GetResult();
        }
    }
}
