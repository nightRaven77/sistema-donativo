using apiDonativos.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using Xunit;

namespace SistemaDonativos.Tests
{
    public class AuthServiceJwtTests
    {
        [Fact]
        public void GenerateToken_WithPkcs1DerKeys_ProducesValidSignedJwtWithExpectedClaims()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "donativos-jwt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                string privPath = Path.Combine(tempDir, "priv.der");
                string pubPath = Path.Combine(tempDir, "pub.der");

                using (var rsa = RSA.Create(2048))
                {
                    File.WriteAllBytes(privPath, rsa.ExportRSAPrivateKey());
                    File.WriteAllBytes(pubPath, rsa.ExportRSAPublicKey());
                }

                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string>
                    {
                        [WebHostDefaults.ContentRootKey] = tempDir,
                        ["Jwt:Asymmetric:PrivateKey"] = privPath,
                        ["Jwt:Asymmetric:PublicKey"] = pubPath
                    })
                    .Build();

                using var authService = new AuthService(config, NullLogger<AuthService>.Instance);
                string token = authService.GenerateToken("erick", bodegaID: 3, id_usuario: 42);

                Assert.False(string.IsNullOrWhiteSpace(token));

                using var verifyRsa = RSA.Create();
                verifyRsa.ImportRSAPublicKey(File.ReadAllBytes(pubPath), out _);

                var validationParams = new TokenValidationParameters
                {
                    IssuerSigningKey = new RsaSecurityKey(verifyRsa),
                    ValidIssuer = "Sistema-Donativos",
                    ValidAudience = "Centro-acopio",
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true
                };

                var handler = new JwtSecurityTokenHandler();
                ClaimsPrincipal principal = handler.ValidateToken(token, validationParams, out _);

                Assert.Equal("erick", principal.FindFirstValue(ClaimTypes.Name));
                Assert.Equal("3", principal.FindFirstValue("BodegaID"));
                Assert.Equal("42", principal.FindFirstValue("id_usuario"));
                Assert.False(string.IsNullOrWhiteSpace(principal.FindFirstValue(JwtRegisteredClaimNames.Jti)));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Fact]
        public void AuthService_WhenPrivateKeyMissing_ThrowsHelpfulFileNotFoundException()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "donativos-jwt-missing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string>
                    {
                        [WebHostDefaults.ContentRootKey] = tempDir,
                        ["Jwt:Asymmetric:PrivateKey"] = Path.Combine(tempDir, "inexistente.der")
                    })
                    .Build();

                var ex = Assert.Throws<FileNotFoundException>(() =>
                    new AuthService(config, NullLogger<AuthService>.Instance));

                Assert.Contains("generate-jwt-keys.sh", ex.Message);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }
}
