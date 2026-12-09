using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Integrations;

internal static class HttpIntegrationHelper
{
    public static async Task<IReadOnlyList<T>> FetchJsonListAsync<T>(
        HttpClient client,
        IntegrationEndpointOptions ep,
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct)
    {
        if (ep.Mode != EnterpriseProviderMode.HttpRest || string.IsNullOrWhiteSpace(ep.BaseUrl))
        {
            throw new InvalidOperationException(
                $"HTTP REST adapter '{ep.ProviderName}' is not configured with a valid BaseUrl.");
        }

        var path = (ep.EndpointPath ?? string.Empty).TrimStart('/');
        var baseUri = ep.BaseUrl.TrimEnd('/');
        var url = $"{baseUri}/{path}?factoryCode={Uri.EscapeDataString(factoryCode)}";
        if (updatedSinceUtc.HasValue)
            url += $"&updatedSince={Uri.EscapeDataString(updatedSinceUtc.Value.ToString("O"))}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuthHeaders(req, ep.AuthHeaderName, ep.ApiKey, ep.BearerToken);

        using var resp = await client.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var items = await resp.Content.ReadFromJsonAsync<List<T>>(cancellationToken: ct);
        return items ?? new List<T>();
    }

    public static void ApplyAuthHeaders(HttpRequestMessage req, string headerName, string apiKey, string bearerToken)
    {
        if (!string.IsNullOrWhiteSpace(bearerToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        if (!string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(headerName))
            req.Headers.TryAddWithoutValidation(headerName, apiKey);
    }
}

public sealed class HttpEmployeeDirectoryAdapter : IEmployeeDirectoryAdapter
{
    private readonly HttpClient _http;
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public HttpEmployeeDirectoryAdapter(HttpClient http, IOptions<EnterpriseIntegrationsOptions> options)
    {
        _http = http;
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.EmployeeDirectory.Mode;
    public string ProviderName => _options.Value.EmployeeDirectory.ProviderName;

    public Task<IReadOnlyList<ExternalEmployeeRecord>> FetchEmployeesAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default) =>
        HttpIntegrationHelper.FetchJsonListAsync<ExternalEmployeeRecord>(
            _http, _options.Value.EmployeeDirectory, factoryCode, updatedSinceUtc, ct);
}

public sealed class HttpDriverRosterAdapter : IDriverRosterAdapter
{
    private readonly HttpClient _http;
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public HttpDriverRosterAdapter(HttpClient http, IOptions<EnterpriseIntegrationsOptions> options)
    {
        _http = http;
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.DriverRoster.Mode;
    public string ProviderName => _options.Value.DriverRoster.ProviderName;

    public Task<IReadOnlyList<ExternalDriverRecord>> FetchDriversAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default) =>
        HttpIntegrationHelper.FetchJsonListAsync<ExternalDriverRecord>(
            _http, _options.Value.DriverRoster, factoryCode, updatedSinceUtc, ct);
}

public sealed class HttpMheInventoryAdapter : IMheInventoryAdapter
{
    private readonly HttpClient _http;
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public HttpMheInventoryAdapter(HttpClient http, IOptions<EnterpriseIntegrationsOptions> options)
    {
        _http = http;
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.MheInventory.Mode;
    public string ProviderName => _options.Value.MheInventory.ProviderName;

    public Task<IReadOnlyList<ExternalMheAssetRecord>> FetchAssetsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default) =>
        HttpIntegrationHelper.FetchJsonListAsync<ExternalMheAssetRecord>(
            _http, _options.Value.MheInventory, factoryCode, updatedSinceUtc, ct);
}

public sealed class HttpMaintenanceSystemAdapter : IMaintenanceSystemAdapter
{
    private readonly HttpClient _http;
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public HttpMaintenanceSystemAdapter(HttpClient http, IOptions<EnterpriseIntegrationsOptions> options)
    {
        _http = http;
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.Maintenance.Mode;
    public string ProviderName => _options.Value.Maintenance.ProviderName;

    public Task<IReadOnlyList<ExternalMaintenanceEventRecord>> FetchMaintenanceEventsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default) =>
        HttpIntegrationHelper.FetchJsonListAsync<ExternalMaintenanceEventRecord>(
            _http, _options.Value.Maintenance, factoryCode, updatedSinceUtc, ct);
}

public sealed class HttpNotificationChannel : INotificationDeliveryChannel
{
    private readonly HttpClient _http;
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public HttpNotificationChannel(
        HttpClient http,
        IOptions<EnterpriseIntegrationsOptions> options,
        NotificationChannelType channelType)
    {
        _http = http;
        _options = options;
        ChannelType = channelType;
    }

    public NotificationChannelType ChannelType { get; }
    public EnterpriseProviderMode Mode => _options.Value.Notifications.Mode;
    public string ProviderName => _options.Value.Notifications.ProviderName;

    public bool IsEnabled
    {
        get
        {
            var cfg = _options.Value.Notifications;
            if (cfg.Mode != EnterpriseProviderMode.HttpRest)
                return false;

            return ChannelType switch
            {
                NotificationChannelType.Email => cfg.EmailEnabled && !string.IsNullOrWhiteSpace(cfg.EmailGatewayUrl),
                NotificationChannelType.Sms => cfg.SmsEnabled && !string.IsNullOrWhiteSpace(cfg.SmsGatewayUrl),
                NotificationChannelType.EnterpriseWebhook => cfg.WebhookEnabled && !string.IsNullOrWhiteSpace(cfg.WebhookUrl),
                _ => false
            };
        }
    }

    public async Task SendAsync(
        NotificationChannelType channel,
        string recipient,
        string subject,
        string body,
        NotificationDispatchRequest request,
        CancellationToken ct = default)
    {
        var cfg = _options.Value.Notifications;
        var targetUrl = channel switch
        {
            NotificationChannelType.Email => cfg.EmailGatewayUrl,
            NotificationChannelType.Sms => cfg.SmsGatewayUrl,
            NotificationChannelType.EnterpriseWebhook => cfg.WebhookUrl,
            _ => throw new InvalidOperationException($"Unsupported HTTP notification channel {channel}.")
        };

        if (string.IsNullOrWhiteSpace(targetUrl))
            throw new InvalidOperationException($"Notification channel {channel} target URL is not configured.");

        using var msg = new HttpRequestMessage(HttpMethod.Post, targetUrl);
        HttpIntegrationHelper.ApplyAuthHeaders(msg, cfg.AuthHeaderName, cfg.ApiKey, string.Empty);
        msg.Headers.TryAddWithoutValidation("X-Idempotency-Key", request.IdempotencyKey);
        msg.Content = JsonContent.Create(new
        {
            factoryId = request.FactoryId,
            bookingId = request.BookingId,
            channel = channel.ToSnakeUpper(),
            templateKey = request.TemplateKey,
            bookingReference = request.BookingReference,
            recipient,
            subject,
            body,
            correlationId = request.CorrelationId
        });

        using var resp = await _http.SendAsync(msg, ct);
        resp.EnsureSuccessStatusCode();
    }
}
