using AlarmHub.Contracts.Panels;

namespace AlarmHub.Ingest.Infrastructure;

/// <summary>
/// Read-only view on the panel registry owned by the API service.
/// </summary>
/// <remarks>
/// Device credentials live in exactly one place (the API database). Ingest asks the API whether a
/// key is valid instead of keeping a second copy of the hashes, which would drift on key rotation.
/// </remarks>
public interface IPanelDirectory
{
    /// <summary>
    /// Verifies that the supplied key belongs to the supplied panel.
    /// </summary>
    /// <param name="panelId">Panel the telemetry claims to come from.</param>
    /// <param name="apiKey">Plaintext key taken from the <c>X-Panel-Key</c> header.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when the API confirms the credential.</returns>
    Task<bool> VerifyPanelKeyAsync(Guid panelId, string apiKey, CancellationToken cancellationToken);

    /// <summary>
    /// Tells the registry that the panel just sent telemetry.
    /// </summary>
    /// <param name="panelId">Panel that reported.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>
    /// Best effort: a failed heartbeat must never turn an accepted event into an error for the device.
    /// </remarks>
    Task MarkSeenAsync(Guid panelId, CancellationToken cancellationToken);

    /// <summary>
    /// Forwards the arming state reported by the panel.
    /// </summary>
    /// <param name="panelId">Panel that reported.</param>
    /// <param name="state">New arming state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>
    /// Best effort for the same reason as the heartbeat: the event is already stored, and a registry
    /// hiccup must not turn into an error for the device.
    /// </remarks>
    Task ReportArmedStateAsync(Guid panelId, PanelArmedState state, CancellationToken cancellationToken);
}
