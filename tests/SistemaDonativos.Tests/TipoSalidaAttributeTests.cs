using apiDonativos.Validation;
using System.ComponentModel.DataAnnotations;
using Xunit;

namespace SistemaDonativos.Tests
{
    public class TipoSalidaAttributeTests
    {
        private readonly TipoSalidaAttribute _attribute = new TipoSalidaAttribute();

        [Theory]
        [InlineData("donacion")]
        [InlineData("merma")]
        [InlineData("baja")]
        [InlineData("DONACION")]
        public void IsValid_TiposPermitidos_RetornaSuccess(string tipo)
        {
            var result = _attribute.GetValidationResult(tipo, new ValidationContext(new object()));
            Assert.Equal(ValidationResult.Success, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("venta")]
        public void IsValid_TiposNoPermitidos_RetornaError(string tipo)
        {
            var result = _attribute.GetValidationResult(tipo, new ValidationContext(new object()));
            Assert.NotEqual(ValidationResult.Success, result);
        }
    }
}
