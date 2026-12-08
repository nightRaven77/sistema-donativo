using apiDonativos.HealthChecks;
using donativos.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace SistemaDonativos.Tests
{
    public class BrandingAndHealthTests
    {
        [Fact]
        public void BrandingOptions_HasNormativeNightRavenDefaults()
        {
            var options = new BrandingOptions();

            Assert.Equal("#111827", options.BaseColor);
            Assert.Equal("#2563EB", options.PrimaryColor);
            Assert.Equal("#B91C1C", options.AccentDangerColor);
            Assert.Equal("#F8FAFC", options.SurfaceColor);
            Assert.Equal("/assets/brand/nightraven/nightraven-mark-on-light.png", options.EmailLogoPath);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task PostgresHealthCheck_MissingConnectionString_ReturnsUnhealthy(string connectionString)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:donativosCn"] = connectionString
                })
                .Build();

            var check = new PostgresHealthCheck(config);
            HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());

            Assert.Equal(HealthStatus.Unhealthy, result.Status);
        }
    }
}
