using donativos.Models;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.IO;

using MimeKit;
using MimeKit.Utils;
using RazorLight;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace donativos.Services
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailService> _logger;
        private readonly IRazorLightEngine _razorEngine;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly BrandingOptions _branding;

        public EmailService(
            IConfiguration configuration,
            ILogger<EmailService> logger,
            IWebHostEnvironment webHostEnvironment,
            IRazorLightEngine razorEngine,
            IOptions<BrandingOptions> brandingOptions)
        {
            _configuration = configuration;
            _logger = logger;
            _razorEngine = razorEngine;
            _webHostEnvironment = webHostEnvironment;
            _branding = brandingOptions?.Value ?? new BrandingOptions();
        }

        public async Task<bool> EnviarCorreoAgradecimientoAsync(EmailAgradecimientoViewModel modelo)
        {
            try
            {
                // Validar configuración
                var emailConfig = _configuration.GetSection("Email");
                if (emailConfig == null || !emailConfig.GetChildren().Any())
                {
                    _logger.LogError("Configuración de correo no encontrada en appsettings.json");
                    return false;
                }

                var smtpServer = emailConfig["SmtpServer"];
                var smtpPort = int.Parse(emailConfig["SmtpPort"] ?? "587");
                var senderEmail = emailConfig["SenderEmail"];
                var senderName = string.IsNullOrWhiteSpace(emailConfig["SenderName"])
                    ? _branding.ShortName
                    : emailConfig["SenderName"];
                var username = emailConfig["Username"];
                var password = emailConfig["Password"];
                var enableSSL = bool.Parse(emailConfig["EnableSSL"] ?? "true");

                // Validar datos del modelo
                if (string.IsNullOrEmpty(modelo?.EmailDestino))
                {
                    _logger.LogWarning("Email de destino no proporcionado");
                    return false;
                }

                modelo.Branding ??= _branding;

                // Resolver logo antes de renderizar para evitar cid: rotos si no existe en disco
                string logoPath = ObtenerRutaLogo();
                bool hasLogo = !string.IsNullOrEmpty(logoPath) && File.Exists(logoPath);
                string logoContentId = hasLogo ? MimeUtils.GenerateMessageId() : null;
                modelo.LogoContentId = logoContentId;

                // Generar HTML de la plantilla White-Label / NightRaven
                var templateContent = @"
                    @model donativos.Models.EmailAgradecimientoViewModel
                    @{
                        var brand = Model.Branding ?? new donativos.Models.BrandingOptions();
                    }
                    <!DOCTYPE html>
<html lang=""es"">
<head>
    <meta charset=""UTF-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <link rel=""preconnect"" href=""https://fonts.googleapis.com"">
    <link rel=""preconnect"" href=""https://fonts.gstatic.com"" crossorigin>
    <link href=""https://fonts.googleapis.com/css2?family=Inter:wght@400;600;700&display=swap"" rel=""stylesheet"">
    <style>
        body { font-family: 'Inter', Arial, sans-serif; line-height: 1.6; color: @brand.BaseColor; background-color: @brand.SurfaceColor; margin: 0; padding: 20px; }
        .container { max-width: 600px; margin: 0 auto; background-color: #ffffff; border: 1px solid #e2e8f0; border-radius: 12px; overflow: hidden; }
        .header { background-color: @brand.BaseColor; border-bottom: 3px solid @brand.PrimaryColor; color: #f8fafc; padding: 24px 20px; text-align: center; }
        .logo-container { margin-bottom: 14px; }
        .logo-badge { display: inline-block; background-color: #ffffff; border-radius: 10px; padding: 6px; line-height: 0; }
        .logo-image { width: 48px; height: 48px; display: block; border: 0; }
        .brand-org { font-size: 12px; font-weight: 600; letter-spacing: 0.06em; text-transform: uppercase; color: #cbd5e1; margin: 0 0 6px 0; }
        .header h1 { margin: 0 0 6px 0; font-size: 22px; font-weight: 700; color: #ffffff; }
        .header p.acopio { margin: 0; font-size: 14px; color: #e2e8f0; }
        .content { padding: 24px 20px; color: @brand.BaseColor; }
        .fecha { color: #475569; font-size: 14px; margin: 10px 0; }
        table { width: 100%; border-collapse: collapse; margin: 20px 0; }
        thead { background-color: @brand.SurfaceColor; }
        th, td { padding: 12px; text-align: left; border-bottom: 1px solid #e2e8f0; }
        th { font-weight: 700; color: @brand.BaseColor; font-size: 13px; }
        .footer { background-color: @brand.SurfaceColor; padding: 16px 20px; text-align: center; font-size: 12px; color: #64748b; border-top: 1px solid #e2e8f0; }
        .footer-brand { margin-top: 6px; font-weight: 600; color: #475569; }
        .signature { margin-top: 28px; font-weight: 700; color: @brand.PrimaryColor; }
    </style>
</head>
<body>
    <div class=""container"">
        <div class=""header"">
            @if (!string.IsNullOrEmpty(Model.LogoContentId))
            {
                <div class=""logo-container"">
                    <span class=""logo-badge"">
                        <img src=""cid:@Model.LogoContentId"" width=""48"" height=""48"" alt=""@brand.MarkAltText"" class=""logo-image"">
                    </span>
                </div>
            }
            <p class=""brand-org"">@brand.OrganizationName</p>
            <h1>¡Gracias por tu donativo!</h1>
            <p class=""acopio"">@Model.NombreCentroAcopio</p>
        </div>
        
        <div class=""content"">
            <p>Estimado(a) <strong>@Model.NombreDonante</strong>,</p>
            
            <p>Deseamos expresar nuestra más sincera gratitud por tu generosa donación. Tu contribución es fundamental para ayudar a quienes más lo necesitan.</p>
            
            <p class=""fecha""><strong>Fecha de recepción:</strong> @Model.FechaRecepcion.ToString(""dd/MM/yyyy HH:mm"")</p>
            
            <h3>Resumen de tu donativo:</h3>
            
            <table>
                <thead>
                    <tr>
                        <th>Artículo</th>
                        <th>Cantidad</th>
                        <th>Unidad</th>
                    </tr>
                </thead>
                <tbody>
                    @foreach (var articulo in Model.Articulos ?? new System.Collections.Generic.List<donativos.Models.ArticuloAgradecimientoDTO>())
                    {
                        <tr>
                            <td>@articulo.Nombre</td>
                            <td style=""text-align: center;"">@articulo.Cantidad</td>
                            <td>@articulo.UnidadMedida</td>
                        </tr>
                    }
                </tbody>
            </table>
            
            <p>Tu donativo nos ayuda a cumplir nuestra misión de solidaridad y apoyo comunitario. Cada contribución, sin importar su tamaño, marca una diferencia positiva.</p>
            
            <div class=""signature"">
                Con gratitud,<br>
                @Model.NombreCentroAcopio
            </div>
        </div>
        
        <div class=""footer"">
            <p style=""margin:0;"">Este es un correo automático. Por favor no responda a esta dirección.</p>
            @if (brand.ShowPoweredBy && !string.IsNullOrWhiteSpace(brand.PoweredByText))
            {
                <p class=""footer-brand"">@brand.PoweredByText</p>
            }
        </div>
    </div>
</body>
</html>";

                // Renderizar la plantilla con el modelo
                var htmlContent = await _razorEngine.CompileRenderStringAsync("email-agradecimiento-v2", templateContent, modelo);

                // Crear mensaje de correo
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(senderName, senderEmail));
                message.To.Add(new MailboxAddress(modelo.NombreDonante, modelo.EmailDestino));
                message.Subject = $"¡Gracias por tu donativo! - {modelo.NombreCentroAcopio}";

                // Crear cuerpo del mensaje con imagen adjunta
                var bodyBuilder = new BodyBuilder { HtmlBody = htmlContent };
                
                if (hasLogo)
                {
                    var image = bodyBuilder.LinkedResources.Add(logoPath);
                    image.ContentId = logoContentId;
                    _logger.LogInformation($"Imagen adjuntada correctamente: {logoPath}");
                }
                else
                {
                    _logger.LogWarning($"No se encontró el archivo de logo para correo: {logoPath}");
                }

                message.Body = bodyBuilder.ToMessageBody();

                // Enviar correo
                using (var client = new SmtpClient())
                {
                    try
                    {
                        // Conectar al servidor SMTP
                        await client.ConnectAsync(smtpServer, smtpPort,
                            enableSSL ? SecureSocketOptions.StartTls : SecureSocketOptions.None);

                        // Autenticarse
                        await client.AuthenticateAsync(username, password);

                        // Enviar el correo
                        await client.SendAsync(message);

                        _logger.LogInformation($"Correo de agradecimiento enviado exitosamente a {modelo.EmailDestino}");
                        return true;
                    }
                    finally
                    {
                        await client.DisconnectAsync(true);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error al enviar correo de agradecimiento: {ex.Message}. Stack: {ex.StackTrace}");
                return false;
            }
        }

        /// <summary>
        /// Resuelve de forma segura la ruta física del logotipo para correo bajo WebRootPath.
        /// </summary>
        private string ObtenerRutaLogo()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_webHostEnvironment.WebRootPath))
                {
                    return null;
                }

                string configuredPath = string.IsNullOrWhiteSpace(_branding.EmailLogoPath)
                    ? _branding.MarkPath
                    : _branding.EmailLogoPath;

                if (string.IsNullOrWhiteSpace(configuredPath))
                {
                    return null;
                }

                string relativePath = configuredPath.TrimStart('~', '/', '\\')
                    .Replace('/', Path.DirectorySeparatorChar)
                    .Replace('\\', Path.DirectorySeparatorChar);

                string webRootFull = Path.GetFullPath(_webHostEnvironment.WebRootPath);
                if (!webRootFull.EndsWith(Path.DirectorySeparatorChar))
                {
                    webRootFull += Path.DirectorySeparatorChar;
                }

                string candidatePath = Path.GetFullPath(Path.Combine(webRootFull, relativePath));
                if (!candidatePath.StartsWith(webRootFull, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Ruta de logo para correo fuera de wwwroot bloqueada: {ConfiguredPath}", configuredPath);
                    return null;
                }

                _logger.LogInformation($"Buscando logo de correo en: {candidatePath}");
                return candidatePath;
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error al obtener ruta del logo: {ex.Message}");
                return null;
            }
        }
    }
}

