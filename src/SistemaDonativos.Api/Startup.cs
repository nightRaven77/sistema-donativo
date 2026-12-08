using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;

using Microsoft.IdentityModel.Tokens;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

using System.Security.Cryptography;
using apiDonativos.HealthChecks;
using apiDonativos.Services;
using apiDonativos.Services.Catalogos;
using apiDonativos.Middleware;

namespace apiDonativos
{
    public class Startup
    {
        public IConfiguration _configuration { get; }
        private readonly String contentRoot;

        public Startup(IConfiguration configuration)
        {
            _configuration = configuration;
            contentRoot = configuration.GetValue<string>(WebHostDefaults.ContentRootKey);
        }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            // Database configuration (PostgreSQL)
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseNpgsql(_configuration.GetConnectionString("donativosCn")));

            // Validar y cargar llave pública RSA (montaje externo en producción)
            string publicKeyConfig = _configuration["Jwt:Asymmetric:PublicKey"] ?? "/app/jwt-keys/donativoPublica.der";
            string pathKey = Path.Combine(contentRoot, publicKeyConfig);
            if (!File.Exists(pathKey))
            {
                throw new FileNotFoundException(
                    $"Clave pública RSA no encontrada en '{pathKey}'. " +
                    "Ejecuta './scripts/generate-jwt-keys.sh' o configura 'Jwt__Asymmetric__PublicKey'.");
            }

            RSA publicRsa = RSA.Create();

            publicRsa.ImportRSAPublicKey(
                    source: File.ReadAllBytes(pathKey),
                    bytesRead: out int _
                );

            // variable que contendrá la llave pública
            RsaSecurityKey publicKey = new RsaSecurityKey(publicRsa);

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            }).AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = _configuration.GetValue<bool>("Jwt:RequireHttpsMetadata", false);
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    IssuerSigningKey = publicKey,
                    ValidAudience = "Centro-acopio",
                    ValidIssuer = "Sistema-Donativos",
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ValidateActor = false,
                    ValidateAudience = true,
                    ValidateIssuer = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,

                    ClockSkew = TimeSpan.FromMinutes(1)
                };
            });

            // ? CONVENCIÓN: Configurar serialización JSON
            // PascalCase en C# ? camelCase en JSON (automático)
            services.AddControllers()
                .AddJsonOptions(options =>
                {
                    // Convierte propiedades C# PascalCase a JSON camelCase
                    options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
                    options.JsonSerializerOptions.DictionaryKeyPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;

                    // Opciones adicionales recomendadas
                    options.JsonSerializerOptions.WriteIndented = false; // Producción: false, Dev: true
                    options.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
                });


            // Servicios con ciclo de vida optimizado
            services.AddSingleton<IAuthService, AuthService>();
            services.AddScoped<IDonador, DonadorService>();
            services.AddScoped<IContactoDonador, contactoDonadorService>();
            services.AddScoped<IArticulo, ArticuloService>();
            services.AddScoped<IDonativo, DonativoService>();
            services.AddScoped<IUsuario, UsuarioService>();
            services.AddScoped<IAlmacen, AlmacenService>();
            services.AddScoped<IBeneficiarioService, BeneficiarioService>();
            services.AddScoped<ITraspaso, TraspasoService>();
            services.AddScoped<ISalida, SalidaService>();

            services.AddScoped<apiDonativos.Services.Reportes.IReportesService, apiDonativos.Services.Reportes.ReportesService>();
            services.AddSingleton<apiDonativos.Services.Reportes.IExcelExportService, apiDonativos.Services.Reportes.ExcelExportService>();

            services.AddScoped<apiDonativos.Services.Consulta.IConsultaService, apiDonativos.Services.Consulta.ConsultaService>();

            // Soporte para Proxy Inverso (Nginx / Caddy / Traefik)
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });

            // Configuración de Swagger/OpenAPI
            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen();

            // Health Checks para monitoreo de estado
            services.AddHealthChecks()
                .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("API Donativos en línea y operativa"))
                .AddCheck<PostgresHealthCheck>("postgresql", tags: new[] { "db", "ready" });
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseForwardedHeaders();

            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();

                //Swagger solo en desarrollo (o configurar por appsettings)
                app.UseSwagger();
                app.UseSwaggerUI(options =>
                {
                    options.SwaggerEndpoint("/swagger/v1/swagger.json", "API Donativos v1");
                    options.RoutePrefix = "swagger"; // Acceder en /swagger
                    options.DocumentTitle = "API Donativos - Documentación";
                });
            }

            // CorrelationId para tracking de requests
            app.UseCorrelationId();

            // Manejo global de excepciones para estandarizar errores 4xx/5xx
            app.UseGlobalExceptionHandler();

            app.UseRouting();

            app.UseAuthentication();
            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                endpoints.MapHealthChecks("/health", new HealthCheckOptions
                {
                    ResponseWriter = async (context, report) =>
                    {
                        context.Response.ContentType = "application/json";
                        var payload = new
                        {
                            status = report.Status.ToString(),
                            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
                            checks = report.Entries.ToDictionary(
                                entry => entry.Key,
                                entry => new
                                {
                                    status = entry.Value.Status.ToString(),
                                    description = entry.Value.Description,
                                    durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2)
                                })
                        };

                        await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
                    }
                });
            });
        }
    }
}
