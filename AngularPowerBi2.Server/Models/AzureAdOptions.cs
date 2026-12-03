namespace AngularPowerBi2.Server.Models
{
    // AzureAdOptions.cs
    public class AzureAdOptions
    {
        public string TenantId { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string ClientSecret { get; set; } = "";
    }

    // PowerBiOptions.cs
    public class PowerBiOptions
    {
        public string WorkspaceId { get; set; } = "";
        public string ReportId { get; set; } = "";
        // Para RLS / identidad efectiva
        public string DashboardId { get; set; } = "";

        public string EffectiveIdentityUsername { get; set; } = ""; // UPN, ej: usuario@tu-dominio.com
        public string[] EffectiveRoles { get; set; } = System.Array.Empty<string>();

    }

    // EmbedInfo.cs
    public class EmbedInfo
    {
        public string EmbedUrl { get; set; } = "";
        public string ReportId { get; set; } = "";
        public string DatasetId { get; set; } = "";
        public string EmbedToken { get; set; } = "";
        public DateTime Expiration { get; set; }
    }

    // NUEVO: para dashboard
    public class DashboardEmbedInfo
    {
        public string EmbedUrl { get; set; } = "";
        public string DashboardId { get; set; } = "";
        public string EmbedToken { get; set; } = "";
        public DateTime Expiration { get; set; }
    }
}
