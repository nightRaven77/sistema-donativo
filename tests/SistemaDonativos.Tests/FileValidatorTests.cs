using apiDonativos.Helpers;
using Xunit;

namespace SistemaDonativos.Tests
{
    public class FileValidatorTests
    {
        [Theory]
        [InlineData("comprobante.pdf")]
        [InlineData("evidencia.PNG")]
        [InlineData("reporte.xlsx")]
        [InlineData("oficio.docx")]
        public void ValidarNombreArchivo_ExtensionesPermitidas_RetornaTrue(string nombre)
        {
            bool valido = FileValidator.ValidarNombreArchivo(nombre, out string error);

            Assert.True(valido);
            Assert.Null(error);
        }

        [Theory]
        [InlineData("payload.exe")]
        [InlineData("script.sh")]
        [InlineData("malware.js")]
        [InlineData("shell.php")]
        [InlineData("sin_extension")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void ValidarNombreArchivo_ArchivosNoPermitidos_RetornaFalse(string nombre)
        {
            bool valido = FileValidator.ValidarNombreArchivo(nombre, out string error);

            Assert.False(valido);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void ValidarNombreArchivo_Excede255Caracteres_RetornaFalse()
        {
            string nombreLargo = new string('a', 252) + ".pdf"; // 256 chars
            bool valido = FileValidator.ValidarNombreArchivo(nombreLargo, out string error);

            Assert.False(valido);
            Assert.Contains("255", error);
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(FileValidator.TamañoMaximoPorArchivo, true)]
        [InlineData(0, false)]
        [InlineData(-10, false)]
        [InlineData(FileValidator.TamañoMaximoPorArchivo + 1, false)]
        public void ValidarTamañoArchivo_RespetaLimites(long bytes, bool esperado)
        {
            bool valido = FileValidator.ValidarTamañoArchivo(bytes, out string error);

            Assert.Equal(esperado, valido);
            if (!esperado)
            {
                Assert.False(string.IsNullOrWhiteSpace(error));
            }
        }
    }
}
