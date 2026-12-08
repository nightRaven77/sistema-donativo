using apiDonativos.Services;
using System;
using Xunit;

namespace SistemaDonativos.Tests
{
    public class PasswordHashHelperTests
    {
        [Fact]
        public void GenerateSalt_Returns32DistinctBytes()
        {
            byte[] salt1 = PasswordHashHelper.GenerateSalt();
            byte[] salt2 = PasswordHashHelper.GenerateSalt();

            Assert.Equal(32, salt1.Length);
            Assert.Equal(32, salt2.Length);
            Assert.NotEqual(salt1, salt2);
        }

        [Fact]
        public void VerifyPassword_ValidPasswordAndSalt_ReturnsTrue()
        {
            byte[] salt = PasswordHashHelper.GenerateSalt();
            byte[] storedHash = PasswordHashHelper.ComputeLegacyCompatibleHash("ClaveSegura#2026", salt);

            Assert.Equal(32, storedHash.Length);
            Assert.True(PasswordHashHelper.VerifyPassword("ClaveSegura#2026", salt, storedHash));
        }

        [Fact]
        public void VerifyPassword_WrongPasswordOrSalt_ReturnsFalse()
        {
            byte[] salt = PasswordHashHelper.GenerateSalt();
            byte[] otherSalt = PasswordHashHelper.GenerateSalt();
            byte[] storedHash = PasswordHashHelper.ComputeLegacyCompatibleHash("ClaveCorrecta", salt);

            Assert.False(PasswordHashHelper.VerifyPassword("ClaveIncorrecta", salt, storedHash));
            Assert.False(PasswordHashHelper.VerifyPassword("ClaveCorrecta", otherSalt, storedHash));
        }

        [Fact]
        public void VerifyPassword_NullOrEmptyInputs_ReturnsFalse()
        {
            byte[] salt = PasswordHashHelper.GenerateSalt();
            byte[] hash = PasswordHashHelper.ComputeLegacyCompatibleHash("abc", salt);

            Assert.False(PasswordHashHelper.VerifyPassword(null, salt, hash));
            Assert.False(PasswordHashHelper.VerifyPassword(string.Empty, salt, hash));
            Assert.False(PasswordHashHelper.VerifyPassword("abc", null, hash));
            Assert.False(PasswordHashHelper.VerifyPassword("abc", Array.Empty<byte>(), hash));
            Assert.False(PasswordHashHelper.VerifyPassword("abc", salt, null));
            Assert.False(PasswordHashHelper.VerifyPassword("abc", salt, Array.Empty<byte>()));
        }
    }
}
