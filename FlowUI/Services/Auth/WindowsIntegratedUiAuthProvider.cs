using System.ComponentModel;
using System.DirectoryServices.Protocols;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using FlowUI.Models;

namespace FlowUI.Services.Auth;

/// <summary>
/// Windows Integrated authentication provider.
/// Resolves the active Windows / OS identity (DOMAIN\user or user@domain.com) and all AD / Windows group memberships,
/// and authenticates against go-flowAPI ([dbo].[flow_api_users] / [dbo].[flow_pipeline_acl]).
/// On Windows, interactive credentials validate via LogonUserW; on Linux, interactive credentials validate via LDAP bind.
/// </summary>
public partial class WindowsIntegratedUiAuthProvider : IUiAuthProvider
{
    private const int LOGON32_LOGON_NETWORK = 3;
    private const int LOGON32_PROVIDER_DEFAULT = 0;
    private static readonly char[] GroupSeparators = [',', ';', '\n', '\r'];

    [LibraryImport("advapi32.dll", EntryPoint = "LogonUserW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LogonUser(
        string lpszUsername,
        string? lpszDomain,
        string lpszPassword,
        int dwLogonType,
        int dwLogonProvider,
        out IntPtr phToken);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr hObject);

    protected readonly FlowApiClient _apiClient;
    protected readonly IHttpContextAccessor _httpContextAccessor;

    public WindowsIntegratedUiAuthProvider(FlowApiClient apiClient, IHttpContextAccessor httpContextAccessor)
    {
        _apiClient = apiClient;
        _httpContextAccessor = httpContextAccessor;
    }

    public virtual string ProviderName => "Windows";
    public virtual string DisplayName => "Windows Integrated Identity (OS / AD User or Group)";
    public virtual string Description => "Uses the active Windows/AD identity (DOMAIN\\User or UPN) and group memberships to authenticate against go-flowAPI.";
    public virtual bool SupportsAutoLogin => true;

    public async Task<AuthResult> AuthenticateAsync(AuthRequest request, CancellationToken ct = default)
    {
        bool requiresPassword = !SupportsAutoLogin;

        if (requiresPassword && string.IsNullOrWhiteSpace(request.Username))
        {
            return AuthResult.Fail("Windows username (e.g. DOMAIN\\user or user@domain.com) is required.", ProviderName);
        }

        if (requiresPassword && string.IsNullOrEmpty(request.Password))
        {
            return AuthResult.Fail("Windows password is required.", ProviderName);
        }

        var (resolvedUser, groups, logonError) = ResolveWindowsIdentityAndGroups(request.Username, request.Password, requiresPassword);
        if (!string.IsNullOrWhiteSpace(logonError))
        {
            return AuthResult.Fail(logonError, ProviderName);
        }

        if (string.IsNullOrWhiteSpace(resolvedUser))
        {
            return AuthResult.Fail("Unable to determine Windows OS identity.", ProviderName);
        }

        // Credentials have already been verified by LogonUserW (Windows) or LDAP bind (Linux),
        // so pass windowsPassword: null to send __WINDOWS_INTEGRATED__ + FLOW_WINDOWS_PROXY_SECRET.
        _apiClient.SetWindowsIntegratedAuth(resolvedUser, groups, windowsPassword: null);

        var (isOnline, authenticatedAs, tokenPerm, statusSummary) = await _apiClient.GetAuthenticatedIdentityAsync(ct);
        if (!isOnline)
        {
            _apiClient.ClearAuth();
            var hint = statusSummary.Contains("401", StringComparison.Ordinal)
                ? " (ensure FLOW_WINDOWS_PROXY_SECRET matches between FlowUI and go-flowAPI when not on loopback)"
                : string.Empty;
            return AuthResult.Fail($"Could not authenticate Windows identity with go-flowAPI ({statusSummary}){hint}.", ProviderName);
        }

        if (string.IsNullOrWhiteSpace(authenticatedAs) || string.IsNullOrWhiteSpace(tokenPerm))
        {
            _apiClient.ClearAuth();
            var displayTarget = string.Equals(resolvedUser, "__AUTO_HOST__", StringComparison.OrdinalIgnoreCase)
                ? "Host Windows Identity (set FLOW_WINDOWS_USER and FLOW_WINDOWS_PROXY_SECRET when go-flowAPI is remote)"
                : resolvedUser;
            return AuthResult.Fail(
                $"Windows identity '{displayTarget}' (or its AD/local group memberships) is not registered or is inactive in go-flowAPI.",
                ProviderName);
        }

        // Lock in the canonical Windows username returned by go-flowAPI
        _apiClient.SetWindowsIntegratedAuth(authenticatedAs, groups, windowsPassword: null);

        var mappedUser = FlowApiClient.MapApiPermissionToUser(
            authenticatedAs,
            tokenPerm,
            ProviderName,
            $"{DisplayName} ({authenticatedAs}) — API permission: {tokenPerm}",
            isActive: true,
            groups: groups);

        if (!mappedUser.IsAdmin)
        {
            try
            {
                var eff = await _apiClient.GetEffectivePermissionsAsync(ct: ct);
                FlowApiClient.ApplyEffectivePermissions(mappedUser, eff);
            }
            catch
            {
                // Older go-flowAPI instances or mocked tests may not implement /api/v1/permissions/effective
            }
        }

        return AuthResult.Success(mappedUser, ProviderName);
    }

    public static string GetDefaultDetectedIdentity()
    {
        var envWinUser = Environment.GetEnvironmentVariable("FLOW_WINDOWS_USER");
        if (!string.IsNullOrWhiteSpace(envWinUser))
        {
            return envWinUser.Trim();
        }

        var hostDomain = Environment.GetEnvironmentVariable("HOST_USERDOMAIN");
        var hostUser = Environment.GetEnvironmentVariable("HOST_USERNAME");
        if (!string.IsNullOrWhiteSpace(hostUser))
        {
            return !string.IsNullOrWhiteSpace(hostDomain)
                ? $"{hostDomain.Trim()}\\{hostUser.Trim()}"
                : hostUser.Trim();
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var currentWinIdentity = WindowsIdentity.GetCurrent();
                if (!string.IsNullOrWhiteSpace(currentWinIdentity?.Name))
                {
                    return currentWinIdentity.Name.Trim();
                }
            }
            catch
            {
                // Ignore
            }

            var domain = Environment.UserDomainName;
            var user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(user))
            {
                return !string.IsNullOrWhiteSpace(domain) ? $"{domain}\\{user}" : user;
            }
        }

        return string.Empty;
    }

    private (string User, List<string> Groups, string? Error) ResolveWindowsIdentityAndGroups(
        string? explicitUsername,
        string? password,
        bool requiresPassword)
    {
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Load static groups from FLOW_WINDOWS_GROUPS
        var envGroups = Environment.GetEnvironmentVariable("FLOW_WINDOWS_GROUPS");
        if (!string.IsNullOrWhiteSpace(envGroups))
        {
            foreach (var g in envGroups.Split(GroupSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(g))
                {
                    groups.Add(g);
                }
            }
        }

        // 2. Load dynamic AD groups populated by krb5-sidecar (FLOW_WINDOWS_GROUPS_FILE)
        var groupsFile = Environment.GetEnvironmentVariable("FLOW_WINDOWS_GROUPS_FILE");
        if (!string.IsNullOrWhiteSpace(groupsFile) && File.Exists(groupsFile.Trim()))
        {
            try
            {
                var fileContent = File.ReadAllText(groupsFile.Trim());
                foreach (var g in fileContent.Split(GroupSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!string.IsNullOrWhiteSpace(g))
                    {
                        groups.Add(g);
                    }
                }
            }
            catch
            {
                // Ignore transient sidecar file lock
            }
        }

        // 3. Interactive credential verification (WindowsCredentials or explicit password)
        if (requiresPassword || (!string.IsNullOrWhiteSpace(explicitUsername) && !string.IsNullOrEmpty(password)))
        {
            var trimmedExplicit = explicitUsername?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmedExplicit) || string.IsNullOrEmpty(password))
            {
                return (string.Empty, new List<string>(), "Windows username and password are required.");
            }

            if (OperatingSystem.IsWindows())
            {
                return AuthenticateWindowsNative(trimmedExplicit, password, groups);
            }

            return AuthenticateLinuxLdap(trimmedExplicit, password, groups);
        }

        // 4. Ambient / auto-login identity resolution
        string ambientUser = string.Empty;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var httpWinIdentity = _httpContextAccessor.HttpContext?.User?.Identity as WindowsIdentity;
                using var currentWinIdentity = httpWinIdentity is null ? WindowsIdentity.GetCurrent() : null;
                var activeWinIdentity = httpWinIdentity ?? currentWinIdentity;

                if (activeWinIdentity is not null)
                {
                    if (!string.IsNullOrWhiteSpace(activeWinIdentity.Name))
                    {
                        ambientUser = activeWinIdentity.Name.Trim();
                    }

                    if (string.IsNullOrWhiteSpace(explicitUsername) ||
                        IsSameWindowsAccount(explicitUsername, ambientUser))
                    {
                        ExtractWindowsGroups(activeWinIdentity, groups);
                    }
                }
            }
            catch
            {
                // Fallback to Environment identity below
            }

            if (string.IsNullOrWhiteSpace(ambientUser))
            {
                var domain = Environment.UserDomainName;
                var user = Environment.UserName;
                ambientUser = !string.IsNullOrWhiteSpace(domain)
                    ? $"{domain}\\{user}"
                    : user;
            }
        }
        else
        {
            var defaultIdentity = GetDefaultDetectedIdentity();
            if (!string.IsNullOrWhiteSpace(defaultIdentity))
            {
                ambientUser = defaultIdentity;
            }
            else
            {
                var httpIdentity = _httpContextAccessor.HttpContext?.User?.Identity;
                if (httpIdentity is { IsAuthenticated: true } && !string.IsNullOrWhiteSpace(httpIdentity.Name))
                {
                    ambientUser = httpIdentity.Name.Trim();
                }
                else
                {
                    ambientUser = "__AUTO_HOST__";
                }
            }
        }

        // Security check: passwordless Windows Integrated login may ONLY authenticate as the
        // ambient OS/session identity (or __AUTO_HOST__). Any different account requires a password.
        var trimmedExplicitUser = explicitUsername?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmedExplicitUser) &&
            !string.Equals(trimmedExplicitUser, "__AUTO_HOST__", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(ambientUser) ||
                string.Equals(ambientUser, "__AUTO_HOST__", StringComparison.OrdinalIgnoreCase) ||
                !IsSameWindowsAccount(trimmedExplicitUser, ambientUser))
            {
                return (string.Empty, new List<string>(),
                    $"A Windows password is required to sign in as a different account ('{trimmedExplicitUser}'). Leave the account blank to use your current Windows identity, or enter the password.");
            }
        }

        var resolvedUser = string.Equals(trimmedExplicitUser, "__AUTO_HOST__", StringComparison.OrdinalIgnoreCase)
            ? "__AUTO_HOST__"
            : ambientUser;

        return (resolvedUser, groups.ToList(), null);
    }

    internal static bool IsSameWindowsAccount(string candidate, string ambient)
    {
        var a = candidate.Trim();
        var b = ambient.Trim();
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // Allow short username match (e.g. "U00001" matching "RSYSLAB\U00001") only when no domain/UPN was specified
        if (!a.Contains('\\') && !a.Contains('@'))
        {
            var slashIdx = b.LastIndexOf('\\');
            if (slashIdx >= 0 && slashIdx + 1 < b.Length)
            {
                return string.Equals(a, b[(slashIdx + 1)..], StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static (string User, List<string> Groups, string? Error) AuthenticateWindowsNative(
        string trimmedExplicit,
        string password,
        HashSet<string> groups)
    {
        string? domain = null;
        string userPart = trimmedExplicit;
        var slashIdx = trimmedExplicit.IndexOf('\\');
        if (slashIdx > 0 && slashIdx + 1 < trimmedExplicit.Length)
        {
            domain = trimmedExplicit[..slashIdx];
            userPart = trimmedExplicit[(slashIdx + 1)..];
        }
        else if (trimmedExplicit.Contains('@'))
        {
            domain = null;
            userPart = trimmedExplicit;
        }

        if (!LogonUser(userPart, domain, password, LOGON32_LOGON_NETWORK, LOGON32_PROVIDER_DEFAULT, out var tokenHandle) ||
            tokenHandle == IntPtr.Zero)
        {
            var win32Err = Marshal.GetLastWin32Error();
            var errDetail = win32Err != 0 ? new Win32Exception(win32Err).Message : "Invalid Windows username or password.";
            return (string.Empty, new List<string>(), $"Windows authentication failed for '{trimmedExplicit}': {errDetail}");
        }

        try
        {
            using var logonIdentity = new WindowsIdentity(tokenHandle);
            var canonicalName = !string.IsNullOrWhiteSpace(logonIdentity.Name)
                ? logonIdentity.Name.Trim()
                : trimmedExplicit;
            ExtractWindowsGroups(logonIdentity, groups);
            return (canonicalName, groups.ToList(), null);
        }
        finally
        {
            CloseHandle(tokenHandle);
        }
    }

    internal static (string User, List<string> Groups, string? Error) AuthenticateLinuxLdap(
        string trimmedExplicit,
        string password,
        HashSet<string> groups)
    {
        var dcHost = Environment.GetEnvironmentVariable("AD_DC_HOST")?.Trim();
        if (string.IsNullOrWhiteSpace(dcHost))
        {
            return (string.Empty, new List<string>(),
                "AD_DC_HOST is not configured. Set AD_DC_HOST (e.g. dc1.rsyslab.com) in FlowUI to validate Active Directory passwords on Linux.");
        }

        var defaultNetbiosDomain = Environment.GetEnvironmentVariable("AD_DOMAIN")?.Trim()
            ?? Environment.GetEnvironmentVariable("HOST_USERDOMAIN")?.Trim()
            ?? "RSYSLAB";
        var defaultRealm = Environment.GetEnvironmentVariable("AD_REALM")?.Trim() ?? "RSYSLAB.COM";
        var baseDn = Environment.GetEnvironmentVariable("AD_LDAP_BASE_DN")?.Trim()
            ?? string.Join(",", defaultRealm.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(p => $"DC={p}"));

        int port = 389;
        bool useSsl = false;
        if (int.TryParse(Environment.GetEnvironmentVariable("AD_LDAP_PORT"), out var envPort) && envPort > 0)
        {
            port = envPort;
            useSsl = port == 636;
        }

        // Parse DOMAIN\user, user@realm, or bare samAccountName
        string netbiosDomain = defaultNetbiosDomain;
        string samAccountName = trimmedExplicit;
        string bindPrincipal;

        var slashIdx = trimmedExplicit.IndexOf('\\');
        if (slashIdx > 0 && slashIdx + 1 < trimmedExplicit.Length)
        {
            netbiosDomain = trimmedExplicit[..slashIdx].Trim();
            samAccountName = trimmedExplicit[(slashIdx + 1)..].Trim();
            bindPrincipal = $"{netbiosDomain}\\{samAccountName}";
        }
        else if (trimmedExplicit.Contains('@'))
        {
            var atIdx = trimmedExplicit.IndexOf('@');
            samAccountName = trimmedExplicit[..atIdx].Trim();
            bindPrincipal = trimmedExplicit;
        }
        else
        {
            bindPrincipal = !string.IsNullOrWhiteSpace(netbiosDomain)
                ? $"{netbiosDomain}\\{samAccountName}"
                : $"{samAccountName}@{defaultRealm}";
        }

        var canonicalUser = !string.IsNullOrWhiteSpace(netbiosDomain)
            ? $"{netbiosDomain}\\{samAccountName}"
            : trimmedExplicit;

        try
        {
            var identifier = new LdapDirectoryIdentifier(dcHost, port, fullyQualifiedDnsHostName: true, connectionless: false);
            using var conn = new LdapConnection(identifier, new NetworkCredential(bindPrincipal, password), AuthType.Negotiate);
            conn.SessionOptions.ProtocolVersion = 3;
            conn.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            if (useSsl)
            {
                conn.SessionOptions.SecureSocketLayer = true;
            }
            conn.Timeout = TimeSpan.FromSeconds(10);

            // Bind validates the user's AD password directly against the Domain Controller
            conn.Bind();

            // Query the user's memberOf groups from Active Directory
            if (!string.IsNullOrWhiteSpace(baseDn))
            {
                var escapedSam = EscapeLdapFilterValue(samAccountName);
                var searchReq = new SearchRequest(
                    baseDn,
                    $"(&(objectClass=user)(sAMAccountName={escapedSam}))",
                    SearchScope.Subtree,
                    "memberOf");

                if (conn.SendRequest(searchReq) is SearchResponse searchResp && searchResp.Entries.Count > 0)
                {
                    var memberOfAttr = searchResp.Entries[0].Attributes["memberOf"];
                    if (memberOfAttr is not null)
                    {
                        for (int i = 0; i < memberOfAttr.Count; i++)
                        {
                            var dn = memberOfAttr[i]?.ToString() ?? string.Empty;
                            var cn = ExtractCnFromDn(dn);
                            if (!string.IsNullOrWhiteSpace(cn))
                            {
                                groups.Add(cn);
                                if (!string.IsNullOrWhiteSpace(netbiosDomain))
                                {
                                    groups.Add($"{netbiosDomain}\\{cn}");
                                }
                            }
                        }
                    }
                }
            }

            return (canonicalUser, groups.ToList(), null);
        }
        catch (LdapException lex)
        {
            return (string.Empty, new List<string>(),
                $"Active Directory authentication failed for '{canonicalUser}' against {dcHost}: {lex.Message}");
        }
        catch (Exception ex)
        {
            return (string.Empty, new List<string>(),
                $"Active Directory LDAP connection error ({dcHost}:{port}): {ex.Message}");
        }
    }

    internal static string ExtractCnFromDn(string dn)
    {
        if (string.IsNullOrWhiteSpace(dn)) return string.Empty;
        foreach (var part in dn.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[3..].Trim();
            }
        }
        return string.Empty;
    }

    internal static string EscapeLdapFilterValue(string value) =>
        value
            .Replace("\\", "\\5c", StringComparison.Ordinal)
            .Replace("*", "\\2a", StringComparison.Ordinal)
            .Replace("(", "\\28", StringComparison.Ordinal)
            .Replace(")", "\\29", StringComparison.Ordinal)
            .Replace("\0", "\\00", StringComparison.Ordinal);

    [SupportedOSPlatform("windows")]
    private static void ExtractWindowsGroups(WindowsIdentity identity, HashSet<string> groups)
    {
        if (identity.Groups is null) return;
        foreach (var sid in identity.Groups)
        {
            try
            {
                var ntAccount = sid.Translate(typeof(NTAccount))?.Value;
                if (!string.IsNullOrWhiteSpace(ntAccount))
                {
                    var trimmedGroup = ntAccount.Trim();
                    groups.Add(trimmedGroup);

                    var slashIdx = trimmedGroup.LastIndexOf('\\');
                    if (slashIdx >= 0 && slashIdx + 1 < trimmedGroup.Length)
                    {
                        groups.Add(trimmedGroup[(slashIdx + 1)..]);
                    }
                }
            }
            catch
            {
                // Some built-in or orphaned SIDs cannot be translated to NTAccount; ignore
            }
        }
    }
}

/// <summary>
/// Interactive Windows / Active Directory Credentials provider (DOMAIN\user or user@domain + password).
/// Prompts explicitly for a Windows username and password, validates via LogonUserW (Windows) or LDAP bind (Linux),
/// and resolves permissions via go-flowAPI.
/// </summary>
public sealed class WindowsCredentialsUiAuthProvider : WindowsIntegratedUiAuthProvider
{
    public WindowsCredentialsUiAuthProvider(FlowApiClient apiClient, IHttpContextAccessor httpContextAccessor)
        : base(apiClient, httpContextAccessor)
    {
    }

    public override string ProviderName => "WindowsCredentials";
    public override string DisplayName => "Windows / AD Credentials (DOMAIN\\User + Password)";
    public override string Description => "Prompts for a Windows username (DOMAIN\\user or UPN) and password, resolving user and group permissions via go-flowAPI.";
    public override bool SupportsAutoLogin => false;
}