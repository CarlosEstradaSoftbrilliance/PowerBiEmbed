using AngularPowerBi2.Server.Models;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace AngularPowerBi2.Server.Services
{
    public interface IPowerBiService
    {
        Task<EmbedInfo> GetEmbedInfoAsync();
        Task<DatasetDiagnostics> GetDatasetDiagnosticsAsync();
        Task<List<DatasourceInfo>> GetDatasetDatasourcesAsync();
        Task<DashboardEmbedInfo> GetDashboardEmbedInfoAsync();


    }

    public record DatasetDiagnostics(
        string DatasetId,
        bool IsEffectiveIdentityRequired,
        bool IsEffectiveIdentityRolesRequired,
        bool IsOnPremGatewayRequired,
        string? TargetStorageMode,
        string? ConfiguredBy,
        string? Notes
    );

    public record DatasourceInfo(string? Id, string? Type, string? ConnectionDetails, string? GatewayId);

    public class PowerBiService: IPowerBiService
    {
        private readonly AzureAdOptions _azure;
        private readonly PowerBiOptions _pbi;

        private readonly IHttpClientFactory _httpFactory;
        private readonly IConfidentialClientApplication _cca;
        private const string PowerBiScope = "https://analysis.windows.net/powerbi/api/.default";

        public PowerBiService(IOptions<AzureAdOptions> azureOptions,
                              IOptions<PowerBiOptions> pbiOptions,
                              IHttpClientFactory httpFactory)
        {
            _azure = azureOptions.Value;
            _pbi = pbiOptions.Value;
            _httpFactory = httpFactory;

            _cca = ConfidentialClientApplicationBuilder
                    .Create(_azure.ClientId)
                    .WithClientSecret(_azure.ClientSecret)
                    .WithAuthority($"https://login.microsoftonline.com/{_azure.TenantId}")
                    .Build();
        }

        private async Task<string> AcquireAccessTokenAsync()
        {
            try
            {
                var result = await _cca.AcquireTokenForClient(new[] { PowerBiScope }).ExecuteAsync();
                return result.AccessToken;
            }
            catch (Microsoft.Identity.Client.MsalServiceException msalEx)
            {
                // Proveer contexto útil para debugging (no incluir secrets)
                throw new InvalidOperationException(
                    $"Error al adquirir token desde Azure AD. Verifica AzureAd:TenantId='{_azure.TenantId}', ClientId. Mensaje original: {msalEx.Message}",
                    msalEx);
            }
        }

        private static async Task<string> ReadResponseBodySafeAsync(HttpResponseMessage resp)
        {
            try
            {
                return await resp.Content.ReadAsStringAsync();
            }
            catch
            {
                return string.Empty;
            }
        }

        public async Task<DatasetDiagnostics> GetDatasetDiagnosticsAsync()
        {
            var accessToken = await AcquireAccessTokenAsync();
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // Report -> datasetId
            var reportUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/reports/{_pbi.ReportId}";
            var reportResp = await client.GetAsync(reportUrl);
            if (!reportResp.IsSuccessStatusCode)
            {
                var body = await ReadResponseBodySafeAsync(reportResp);
                throw new InvalidOperationException($"GET {reportUrl} -> {(int)reportResp.StatusCode} {reportResp.ReasonPhrase}. Body: {body}");
            }
            using var repStream = await reportResp.Content.ReadAsStreamAsync();
            using var repJson = await JsonDocument.ParseAsync(repStream);
            var datasetId = repJson.RootElement.GetProperty("datasetId").GetString()
                            ?? throw new InvalidOperationException("datasetId no encontrado en el reporte.");

            // Intento 1: dataset en el workspace actual
            var dsUrlInGroup = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/datasets/{datasetId}";
            var dsResp = await client.GetAsync(dsUrlInGroup);

            string? notes = null;

            if (!dsResp.IsSuccessStatusCode)
            {
                // Puede ser dataset compartido u otro workspace
                var body = await ReadResponseBodySafeAsync(dsResp);
                notes = $"Dataset no accesible desde el workspace '{_pbi.WorkspaceId}'. Código {(int)dsResp.StatusCode}. Body: {body}";

                // Intento 2: a nivel tenant
                var dsUrl = $"https://api.powerbi.com/v1.0/myorg/datasets/{datasetId}";
                var dsResp2 = await client.GetAsync(dsUrl);
                if (!dsResp2.IsSuccessStatusCode)
                {
                    return new DatasetDiagnostics(datasetId, false, false, false, null, null, notes);
                }

                using var dsStream2 = await dsResp2.Content.ReadAsStreamAsync();
                using var dsJson2 = await JsonDocument.ParseAsync(dsStream2);
                var root2 = dsJson2.RootElement;

                bool ie = root2.TryGetProperty("isEffectiveIdentityRequired", out var p1) && p1.ValueKind == JsonValueKind.True;
                bool ier = root2.TryGetProperty("isEffectiveIdentityRolesRequired", out var p2) && p2.ValueKind == JsonValueKind.True;
                bool gw = root2.TryGetProperty("isOnPremGatewayRequired", out var p3) && p3.ValueKind == JsonValueKind.True;
                string? sm = root2.TryGetProperty("targetStorageMode", out var p4) ? p4.GetString() : null;
                string? cb = root2.TryGetProperty("configuredBy", out var p5) ? p5.GetString() : null;

                return new DatasetDiagnostics(datasetId, ie, ier, gw, sm, cb, notes);
            }
            else
            {
                using var dsStream = await dsResp.Content.ReadAsStreamAsync();
                using var dsJson = await JsonDocument.ParseAsync(dsStream);
                var root = dsJson.RootElement;

                bool ie = root.TryGetProperty("isEffectiveIdentityRequired", out var p1) && p1.ValueKind == JsonValueKind.True;
                bool ier = root.TryGetProperty("isEffectiveIdentityRolesRequired", out var p2) && p2.ValueKind == JsonValueKind.True;
                bool gw = root.TryGetProperty("isOnPremGatewayRequired", out var p3) && p3.ValueKind == JsonValueKind.True;
                string? sm = root.TryGetProperty("targetStorageMode", out var p4) ? p4.GetString() : null;
                string? cb = root.TryGetProperty("configuredBy", out var p5) ? p5.GetString() : null;

                return new DatasetDiagnostics(datasetId, ie, ier, gw, sm, cb, notes);
            }
        }

        public async Task<List<DatasourceInfo>> GetDatasetDatasourcesAsync()
        {
            var accessToken = await AcquireAccessTokenAsync();
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // 1) Report -> datasetId
            var reportUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/reports/{_pbi.ReportId}";
            var reportResp = await client.GetAsync(reportUrl);
            reportResp.EnsureSuccessStatusCode();
            using var repStream = await reportResp.Content.ReadAsStreamAsync();
            using var repJson = await JsonDocument.ParseAsync(repStream);
            var datasetId = repJson.RootElement.GetProperty("datasetId").GetString() ?? "";

            // 2) Datasources del dataset
            var url = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/datasets/{datasetId}/datasources";
            var resp = await client.GetAsync(url);
            resp.EnsureSuccessStatusCode();

            using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var list = new List<DatasourceInfo>();

            static string? AsString(JsonElement el) => el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                JsonValueKind.Number => el.GetRawText(),
                JsonValueKind.True or JsonValueKind.False => el.GetRawText(),
                JsonValueKind.Object or JsonValueKind.Array => el.GetRawText(), // JSON crudo cuando no es string
                _ => null
            };

            if (doc.RootElement.TryGetProperty("value", out var arr))
            {
                foreach (var it in arr.EnumerateArray())
                {
                    string? id = null, type = null, connectionDetails = null, gatewayId = null;

                    if (it.TryGetProperty("datasourceId", out var idEl)) id = AsString(idEl);
                    else if (it.TryGetProperty("id", out var id2)) id = AsString(id2);

                    if (it.TryGetProperty("datasourceType", out var tpEl)) type = AsString(tpEl);
                    else if (it.TryGetProperty("type", out var tp2)) type = AsString(tp2);

                    if (it.TryGetProperty("connectionDetails", out var cdEl)) connectionDetails = AsString(cdEl);
                    else if (it.TryGetProperty("connectionString", out var csEl)) connectionDetails = AsString(csEl);

                    if (it.TryGetProperty("gatewayId", out var gwEl)) gatewayId = AsString(gwEl);

                    list.Add(new DatasourceInfo(id, type, connectionDetails, gatewayId));
                }
            }
            return list;
        }

        public async Task<EmbedInfo> GetEmbedInfoAsync()
        {
            var accessToken = await AcquireAccessTokenAsync();
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // 1) Obtener metadata del reporte
            var reportUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/reports/{_pbi.ReportId}";
            var reportResp = await client.GetAsync(reportUrl);
            if (!reportResp.IsSuccessStatusCode)
            {
                var body = await ReadResponseBodySafeAsync(reportResp);
                throw new InvalidOperationException($"GET {reportUrl} returned {(int)reportResp.StatusCode} {reportResp.ReasonPhrase}. Body: {body}");
            }
            using var repStream = await reportResp.Content.ReadAsStreamAsync();
            var repJson = await JsonDocument.ParseAsync(repStream);

            var reportId = repJson.RootElement.GetProperty("id").GetString() ?? "";
            var embedUrl = repJson.RootElement.GetProperty("embedUrl").GetString() ?? "";
            var datasetId = repJson.RootElement.GetProperty("datasetId").GetString() ?? "";

            // 2) Generar embed token para el reporte
            var generateTokenUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/reports/{reportId}/GenerateToken";

            object tokenRequest;
            if (!string.IsNullOrWhiteSpace(_pbi.EffectiveIdentityUsername))
            {
                tokenRequest = new
                {
                    accessLevel = "View",
                    identities = new[]
                    {
                    new
                    {
                        username = _pbi.EffectiveIdentityUsername,
                        roles = _pbi.EffectiveRoles,             // puede ser [] si no tienes roles específicos
                        datasets = new[] { datasetId },
                        identityProvider = "AzureAD"
                    }
                 }
                };
            }
            else
            {
                // Petición básica (fallará con 400 si el dataset exige identidad efectiva)
                tokenRequest = new { accessLevel = "View" };
            }

            var tokenContent = new StringContent(JsonSerializer.Serialize(tokenRequest), System.Text.Encoding.UTF8, "application/json");
            var tokenResp = await client.PostAsync(generateTokenUrl, tokenContent);
            if (!tokenResp.IsSuccessStatusCode)
            {
                var body = await ReadResponseBodySafeAsync(tokenResp);
                throw new InvalidOperationException($"POST {generateTokenUrl} returned {(int)tokenResp.StatusCode} {tokenResp.ReasonPhrase}. Body: {body}");
            }
            using var tokenStream = await tokenResp.Content.ReadAsStreamAsync();
            var tokenJson = await JsonDocument.ParseAsync(tokenStream);
            var embedToken = tokenJson.RootElement.GetProperty("token").GetString() ?? "";
            var expiration = tokenJson.RootElement.TryGetProperty("expiration", out var expEl)
                             ? expEl.GetDateTime() : DateTime.UtcNow.AddMinutes(60);

            return new EmbedInfo
            {
                EmbedUrl = embedUrl,
                ReportId = reportId,
                DatasetId = datasetId,
                EmbedToken = embedToken,
                Expiration = expiration
            };
        }

        public async Task<DashboardEmbedInfo> GetDashboardEmbedInfoAsync()
        {
            var accessToken = await AcquireAccessTokenAsync();
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // 1) Obtener metadata del dashboard
            var dashboardId = _pbi.DashboardId;
            var dashUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/dashboards/{dashboardId}";
            var dashResp = await client.GetAsync(dashUrl);
            if (!dashResp.IsSuccessStatusCode)
            {
                var body = await ReadResponseBodySafeAsync(dashResp);
                throw new InvalidOperationException($"GET {dashUrl} -> {(int)dashResp.StatusCode} {dashResp.ReasonPhrase}. Body: {body}");
            }
            using var dashStream = await dashResp.Content.ReadAsStreamAsync();
            using var dashJson = await JsonDocument.ParseAsync(dashStream);
            var embedUrl = dashJson.RootElement.GetProperty("embedUrl").GetString() ?? "";

            // 2) (Opcional pero frecuente) si tu modelo requiere identidad, puedes pasar identities aquí también.
            // Nota: si el dashboard contiene tiles de varios datasets con RLS/SSO, valora embeber tiles individualmente.
            var genUrl = $"https://api.powerbi.com/v1.0/myorg/groups/{_pbi.WorkspaceId}/dashboards/{dashboardId}/GenerateToken";

            object tokenRequest;
            if (!string.IsNullOrWhiteSpace(_pbi.EffectiveIdentityUsername))
            {
                tokenRequest = new
                {
                    accessLevel = "View",
                    identities = new[]
                    {
                        new {
                            username = _pbi.EffectiveIdentityUsername,
                            roles = _pbi.EffectiveRoles,
                            // Para dashboard no es obligatorio pasar datasets aquí; el servicio aplica identidad al contexto
                            identityProvider = "AzureAD"
                        }
                    }
                };
            }
            else
            {
                tokenRequest = new { accessLevel = "View" };
            }

            var tokenContent = new StringContent(JsonSerializer.Serialize(tokenRequest), System.Text.Encoding.UTF8, "application/json");
            var tokenResp = await client.PostAsync(genUrl, tokenContent);
            if (!tokenResp.IsSuccessStatusCode)
            {
                var body = await ReadResponseBodySafeAsync(tokenResp);
                throw new InvalidOperationException($"POST {genUrl} -> {(int)tokenResp.StatusCode} {tokenResp.ReasonPhrase}. Body: {body}");
            }
            using var tokenStream = await tokenResp.Content.ReadAsStreamAsync();
            using var tokenJson = await JsonDocument.ParseAsync(tokenStream);
            var embedToken = tokenJson.RootElement.GetProperty("token").GetString() ?? "";
            var expiration = tokenJson.RootElement.TryGetProperty("expiration", out var expEl)
                             ? expEl.GetDateTime() : DateTime.UtcNow.AddMinutes(60);

            return new DashboardEmbedInfo
            {
                EmbedUrl = embedUrl,
                DashboardId = dashboardId,
                EmbedToken = embedToken,
                Expiration = expiration
            };
        }

    }
}
