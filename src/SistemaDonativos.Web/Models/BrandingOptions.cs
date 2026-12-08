namespace donativos.Models
{
    /// <summary>
    /// Opciones de identidad visual configurables (White-Label).
    /// Por defecto aplica la identidad normativa NightRaven v1.0 y permite
    /// personalizar nombre, logotipos y paleta por cliente mediante appsettings o variables Branding__*.
    /// </summary>
    public class BrandingOptions
    {
        public string OrganizationName { get; set; } = "Sistema Integral de Donativos";
        public string ShortName { get; set; } = "Sistema de Donativos";
        public string Subtitle { get; set; } = "Control de Inventario y Acopio";

        public string LogoDarkPath { get; set; } = "/assets/brand/nightraven/logo-normative.svg";
        public string LogoLightPath { get; set; } = "/assets/brand/nightraven/logo-on-light.svg";
        public string LogoAltText { get; set; } = "NightRaven77 - Software Engineering";

        public string MarkPath { get; set; } = "/assets/brand/nightraven/nightraven-mark-on-light.svg";
        public string MarkAltText { get; set; } = "NightRaven";
        public string EmailLogoPath { get; set; } = "/assets/brand/nightraven/nightraven-mark-on-light.png";
        public string FaviconPath { get; set; } = "/assets/brand/nightraven/nightraven-mark-on-light.svg";

        public string PrimaryColor { get; set; } = "#2563EB";
        public string BaseColor { get; set; } = "#111827";
        public string AccentDangerColor { get; set; } = "#B91C1C";
        public string SurfaceColor { get; set; } = "#F8FAFC";

        public bool ShowPoweredBy { get; set; } = true;
        public string PoweredByText { get; set; } = "Erick David Mejía Pérez · NightRaven";
    }
}
