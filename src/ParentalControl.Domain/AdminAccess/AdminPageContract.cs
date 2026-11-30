namespace ParentalControl.Domain.AdminAccess;

/// <summary>
/// The contract of the web admin page (web/admin/index.html, ADR 0009) for its two hosts: the service on the PC
/// (<c>AdminSpa.cs</c>) and the Policy Server (<c>ServerAdminSpa.cs</c>, central-policy-server design D16). The host
/// replaces each placeholder of index.html one time and sends the page with <see cref="ContentSecurityPolicy"/>.
/// </summary>
public static class AdminPageContract
{
    /// <summary>The policy of issue #25: no inline script or style, no frames, no other origin.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; " +
        "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    /// <summary>Meta tag <c>pc-admin-view</c>: the view that the host selected for this request.</summary>
    public const string ViewPlaceholder = "__PC_ADMIN_VIEW__";

    /// <summary>Meta tag <c>pc-version</c>: the version text of the host.</summary>
    public const string VersionPlaceholder = "__PC_VERSION__";

    /// <summary>Meta tag <c>pc-admin-host</c>: <see cref="HostPc"/> or <see cref="HostServer"/>.</summary>
    public const string HostPlaceholder = "__PC_ADMIN_HOST__";

    /// <summary>
    /// Meta tag <c>pc-server-url</c>: the address of the Policy Server for the view <see cref="ViewManaged"/> (design D12).
    /// The host writes it attribute-encoded, and an empty value for each other view and on the server.
    /// </summary>
    public const string ServerUrlPlaceholder = "__PC_SERVER_URL__";

    public const string HostPc = "pc";
    public const string HostServer = "server";

    public const string ViewSetup = "setup";
    public const string ViewLogin = "login";
    public const string ViewRefused = "refused";
    public const string ViewApp = "app";

    /// <summary>The PC in Server Mode (central-policy-server, design D12): only the text of the Policy Server.</summary>
    public const string ViewManaged = "managed";
}
