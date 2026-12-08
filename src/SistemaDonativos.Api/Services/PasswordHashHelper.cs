using System;
using System.Security.Cryptography;
using System.Text;

namespace apiDonativos.Services
{
    /// <summary>
    /// Helper criptográfico compatible con el esquema heredado de HASHBYTES('SHA2_256', ...) de SQL Server
    /// para validar credenciales existentes sin obligar a restablecer contraseñas.
    /// </summary>
    internal static class PasswordHashHelper
    {
        /// <summary>
        /// Genera un salt aleatorio de 32 bytes.
        /// </summary>
        public static byte[] GenerateSalt() => RandomNumberGenerator.GetBytes(32);

        /// <summary>
        /// Calcula el hash SHA-256 usando UTF-16LE sobre (password + primeros 64 chars de "0x" + HEX(salt)),
        /// replicando exactamente: HASHBYTES('SHA2_256', @pass + CONVERT(VARCHAR(64), @salt, 1)).
        /// </summary>
        public static byte[] ComputeLegacyCompatibleHash(string password, byte[] salt)
        {
            if (password == null) throw new ArgumentNullException(nameof(password));
            if (salt == null) throw new ArgumentNullException(nameof(salt));

            string saltHex = "0x" + Convert.ToHexString(salt);
            if (saltHex.Length > 64)
            {
                saltHex = saltHex.Substring(0, 64);
            }

            string combined = password + saltHex;
            byte[] utf16Bytes = Encoding.Unicode.GetBytes(combined);
            return SHA256.HashData(utf16Bytes);
        }

        /// <summary>
        /// Compara en tiempo constante una contraseña en texto plano contra el salt y hash almacenados.
        /// </summary>
        public static bool VerifyPassword(string password, byte[] salt, byte[] storedHash)
        {
            if (string.IsNullOrEmpty(password) || salt == null || salt.Length == 0 || storedHash == null || storedHash.Length == 0)
            {
                return false;
            }

            byte[] computedHash = ComputeLegacyCompatibleHash(password, salt);
            return CryptographicOperations.FixedTimeEquals(computedHash, storedHash);
        }
    }
}
