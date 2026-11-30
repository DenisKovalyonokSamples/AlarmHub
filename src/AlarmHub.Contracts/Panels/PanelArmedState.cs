namespace AlarmHub.Contracts.Panels;

/// <summary>
/// Arming state of an alarm panel, as last reported by the device or set by an operator.
/// </summary>
/// <remarks>
/// Armed means the panel watches its zones; Disarmed means the customer is at home or the system is
/// under maintenance, so zone activity must not page the monitoring centre. Unknown means the panel
/// never reported and the platform must not guess.
/// </remarks>
public enum PanelArmedState
{
    /// <summary>No arming information yet.</summary>
    Unknown = 0,

    /// <summary>The panel watches its zones.</summary>
    Armed = 1,

    /// <summary>The panel is disarmed and zone activity is not an alarm.</summary>
    Disarmed = 2
}
