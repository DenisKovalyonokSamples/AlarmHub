using System.Net;
using System.Net.Http.Json;
using AlarmHub.Contracts.Panels;

namespace AlarmHub.Ingest.Infrastructure;

/// <summary>
/// HTTP client that asks the API service to validate panel credentials.
/// </summary>
/// <remarks>
/// The call is deliberately small and cacheable later; at current volumes one extra round trip per
/// batch of telemetry is cheaper than duplicating panel secrets across services.
/// </remarks>
/// <param name="httpClient">Configured client with the API base address.</param>
public sealed class HttpPanelDirectory(HttpClient httpClient) : IPanelDirectory
{
    /// <inheritdoc />
    public async Task<bool> VerifyPanelKeyAsync(Guid panelId, string apiKey, CancellationToken cancellationToken)
    {
        VerifyPanelKeyRequest request = new(panelId, apiKey);

        using HttpResponseMessage response = await httpClient
            .PostAsJsonAsync("/internal/panels/verify", request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();

        VerifyPanelKeyResponse? result = await response.Content
            .ReadFromJsonAsync<VerifyPanelKeyResponse>(cancellationToken);

        return result?.IsValid ?? false;
    }

    /// <inheritdoc />
    public async Task MarkSeenAsync(Guid panelId, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient
            .PostAsync($"/internal/panels/{panelId}/heartbeat", content: null, cancellationToken);

        // 404 means the panel is gone (decommissioned while a retry was in flight); nothing to record.
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    /// <inheritdoc />
    public async Task ReportArmedStateAsync(Guid panelId, PanelArmedState state, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            $"/internal/panels/{panelId}/armed-state",
            new ReportArmedStateRequest(state),
            cancellationToken);

        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    /// <summary>Body sent when the panel changes its arming state.</summary>
    /// <param name="ArmedState">New state.</param>
    private sealed record ReportArmedStateRequest(PanelArmedState ArmedState);

    /// <summary>Request body sent to the API.</summary>
    /// <param name="PanelId">Panel identifier.</param>
    /// <param name="ApiKey">Plaintext key presented by the device.</param>
    private sealed record VerifyPanelKeyRequest(Guid PanelId, string ApiKey);

    /// <summary>Response returned by the API.</summary>
    /// <param name="IsValid">True when the key matches the stored hash.</param>
    private sealed record VerifyPanelKeyResponse(bool IsValid);
}
