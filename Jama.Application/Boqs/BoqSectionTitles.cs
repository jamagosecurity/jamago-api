namespace Jama.Application.Boqs;

/// <summary>
/// The section headings a quotation may use, fixed by the business.
///
/// Not free text: a heading is the first thing a client reads down the page, and
/// letting each member of staff invent their own produced "Ground floor" on one
/// quotation and "Car park" on the next for what is the same class of equipment.
/// A caller sending anything else is refused rather than quietly corrected —
/// silently rewriting a heading would put words on a client-facing document that
/// nobody chose.
/// </summary>
public static class BoqSectionTitles
{
    public const string MainCctv = "Main CCTV System";
    public const string CameraAccessories = "Camera Accessories";
    public const string PrimaryStorage = "Primary Storage";

    /// <summary>A second, separate recording path — its own NVR/server, not a
    /// spare disk in the primary one. Priced as its own section because it is
    /// bought as its own hardware.</summary>
    public const string FailoverStorage = "Failover storage";

    public const string VmsServer = "VMS & Server";
    public const string Monitors = "Monitors and Work Stations";
    public const string Switches = "Switch & Components";
    public const string RackUps = "Rack & UPS";
    public const string Kpoi = "Key Point of Interest Camera (KPOI)";
    public const string Anpr = "Automatic Number Plate Recognition (ANPR)";
    public const string PassiveComponents = "Passive Components & Cables";
    public const string AccessControl = "Access Control System";

    /// <summary>Villa and project systems beyond CCTV — quoted in the Non-MOI &amp; Villa
    /// panel only; an MOI quotation never shows them.</summary>
    public const string SoundSystem = "Sound System";
    public const string TvSatellite = "TV & Satellite";
    public const string SmartHome = "Smart Home";
    public const string TelephonePbx = "Telephone & PBX";

    /// <summary>Labour, printed last — a client reads the equipment first and the
    /// work to install it after, which is the order the trade quotes in.</summary>
    public const string Service = "Service";

    /// <summary>Non-MOI &amp; Villa headings, named by system (2026-12-21). The MOI panel keeps
    /// the names above; the older project names stay accepted so saved quotations still open.</summary>
    public const string MainNetworking = "Main Networking System";
    public const string DoorAccessControl = "Door Open & Access Control System";
    public const string IntercomTelephone = "Intercom & Telephone System";
    public const string TvSystem = "TV System";
    public const string SmartHomeAutomation = "Smart Home Automation System";
    public const string GateBarrier = "Gate & Barrier Automation System";
    public const string FireAlarm = "Fire Alarm System";
    public const string IntrusionAlarm = "Intrusion Alarm System";

    /// <summary>In the order they should appear on the document.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        MainCctv,
        CameraAccessories,
        PrimaryStorage,
        FailoverStorage,
        VmsServer,
        Monitors,
        Switches,
        MainNetworking,
        RackUps,
        Kpoi,
        Anpr,
        PassiveComponents,
        AccessControl,
        DoorAccessControl,
        IntercomTelephone,
        SoundSystem,
        TvSatellite,
        SmartHome,
        TelephonePbx,
        TvSystem,
        SmartHomeAutomation,
        GateBarrier,
        FireAlarm,
        IntrusionAlarm,
        Service,
    ];

    /// <summary>Case-insensitive: the client sends back what it was given, but a
    /// difference in casing is not a reason to reject a quotation.</summary>
    public static bool IsAllowed(string? title) =>
        !string.IsNullOrWhiteSpace(title)
        && All.Any(x => string.Equals(x, title.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Maps any accepted spelling onto the canonical one, so the stored
    /// heading is the one the business wrote.</summary>
    public static string Canonical(string? title) =>
        All.FirstOrDefault(x => string.Equals(x, title?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? string.Empty;
}
