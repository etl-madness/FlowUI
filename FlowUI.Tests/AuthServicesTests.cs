using System.Net;
using System.Reflection;
using System.Security.Claims;
using FlowUI.Config;
using FlowUI.Models;
using FlowUI.Services;
using FlowUI.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace FlowUI.Tests;

internal sealed class FakeUiAuthProvider : IUiAuthProvider
{
    public string ProviderName { get; init; } = "ApiBasic";
    public string DisplayName { get; init; } = "Fake Provider";
    public string Description { get; init; } = "Fake auth provider for unit testing";
    public bool SupportsAutoLogin { get; init; }
    public Func<AuthRequest, Task<AuthResult>> Handler { get; set; } =
        req => Task.FromResult(AuthResult.Success(new AppUser
        {
            Username = string.IsNullOrEmpty(req.Username) ? "auto_user" : req.Username,
            IsAdmin = true,
            IsActive = true,
            AuthProvider = "ApiBasic"
        }, "ApiBasic"));

    public Task<AuthResult> AuthenticateAsync(AuthRequest request, CancellationToken ct = default) =>
        Handler(request);
}

public class AuthServicesTests
{
    private static FlowApiClient CreateApiClient(FakeHttpMessageHandler? handler = null)
    {
        handler ??= new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.JsonResponse("{}"));
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:8080") };
        return new FlowApiClient(http, NullLogger<FlowApiClient>.Instance);
    }

    [Fact]
    public async Task UiAuthenticationService_Login_Claims_SwitchProvider_Refresh_And_Logout_WorkCorrectly()
    {
        Assert.Throws<InvalidOperationException>(() => new UiAuthenticationService([], CreateApiClient()));

        var basicProvider = new FakeUiAuthProvider { ProviderName = "ApiBasic", SupportsAutoLogin = false };
        var winProvider = new FakeUiAuthProvider { ProviderName = "Windows", SupportsAutoLogin = true };

        var handler = new FakeHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/users")
            {
                return FakeHttpMessageHandler.JsonResponse("""
                    {"users":[{"username":"alice","permission":"execution-only","is_active":true,"description":"Updated perm"}]}
                    """);
            }
            return FakeHttpMessageHandler.JsonResponse("{}");
        });
        var apiClient = CreateApiClient(handler);
        var authService = new UiAuthenticationService([basicProvider, winProvider], apiClient);

        Assert.False(authService.IsAuthenticated);
        Assert.False(authService.CanRead);
        Assert.False(authService.CanCreate);
        Assert.False(authService.CanUpdate);
        Assert.False(authService.CanDelete);
        Assert.False(authService.CanExecute);
        Assert.False(authService.IsAdmin);
        Assert.Equal(2, authService.AvailableProviders.Count);
        Assert.Equal(2, authService.GetAvailableProviders().Count);
        Assert.NotNull(authService.ActiveProvider);
        Assert.NotNull(authService.CurrentPermissions);

        // Refresh when unauthenticated is a no-op
        await authService.RefreshCurrentUserPermissionsAsync();

        // Auto-login fails when active provider does not support auto-login
        var autoFail = await authService.TryAutoLoginAsync();
        Assert.False(autoFail.Succeeded);

        // Interactive login with providerOverride succeeds
        UiAuthenticationService iAuth = authService;
        var loginRes = await iAuth.LoginAsync("alice", "pw123", "ApiBasic");
        Assert.True(loginRes.Succeeded);
        Assert.True(authService.IsAuthenticated);
        Assert.True(authService.IsAdmin);
        Assert.True(authService.CanCreate);
        Assert.True(authService.CanUpdate);
        Assert.True(authService.CanDelete);
        Assert.True(authService.CanExecute);

        // TryAutoLogin when already authenticated returns current user immediately
        var autoAlready = await authService.TryAutoLoginAsync();
        Assert.True(autoAlready.Succeeded);
        Assert.Equal("alice", autoAlready.User?.Username);

        var authState = await authService.GetAuthenticationStateAsync();
        Assert.Equal("alice", authState.User.Identity?.Name);
        Assert.True(authState.User.IsInRole("Admin"));
        Assert.Equal("True", authState.User.FindFirstValue("is_admin"));

        // Refresh permissions downgrades alice to execution-only from API
        await authService.RefreshCurrentUserPermissionsAsync();
        Assert.False(authService.IsAdmin);
        Assert.False(authService.CanCreate);
        Assert.True(authService.CanExecute);
        Assert.True(authService.CanRead);

        var nonAdminState = await authService.GetAuthenticationStateAsync();
        Assert.False(nonAdminState.User.IsInRole("Admin"));

        // Switch provider to Windows and test auto-login after LogoutAsync
        await iAuth.LogoutAsync();
        Assert.False(authService.IsAuthenticated);

        authService.SetActiveProvider("  ");
        authService.SetActiveProvider("NonExistent");
        authService.SetActiveProvider("Windows");
        Assert.Equal("Windows", authService.ActiveProviderName);
        var autoOk = await authService.TryAutoLoginAsync();
        Assert.True(autoOk.Succeeded);
        Assert.True(authService.IsAuthenticated);
    }

    [Fact]
    public async Task FlowApiPassthroughAuthProvider_HandlesAllResponsesAndErrors()
    {
        var apiClient = CreateApiClient();
        HttpResponseMessage nextResp = FakeHttpMessageHandler.JsonResponse("{}", HttpStatusCode.Unauthorized);
        bool throwOnSend = false;

        var factory = new ConfigurableHttpClientFactory(_ =>
        {
            if (throwOnSend) throw new HttpRequestException("Connection refused");
            return nextResp;
        });

        var provider = new FlowApiPassthroughAuthProvider(factory, apiClient);

        Assert.Equal("ApiBasic", provider.ProviderName);
        Assert.NotEmpty(provider.DisplayName);
        Assert.NotEmpty(provider.Description);
        Assert.False(provider.SupportsAutoLogin);
        Assert.True(((IUiAuthProvider)provider).RequiresPasswordPrompt);

        // Empty credentials
        var emptyRes = await provider.AuthenticateAsync(new AuthRequest { Username = "", Password = "" });
        Assert.False(emptyRes.Succeeded);
        Assert.Contains("Username and password are required", emptyRes.ErrorMessage);

        // 401 Unauthorized
        var unauthRes = await provider.AuthenticateAsync(new AuthRequest { Username = "bob", Password = "bad" });
        Assert.False(unauthRes.Succeeded);
        Assert.Contains("rejected credentials", unauthRes.ErrorMessage);

        // 200 OK but invalid JSON / missing fields
        nextResp = FakeHttpMessageHandler.JsonResponse("not-json", HttpStatusCode.OK);
        var invalidJsonRes = await provider.AuthenticateAsync(new AuthRequest { Username = "bob", Password = "pw" });
        Assert.False(invalidJsonRes.Succeeded);
        Assert.Contains("Invalid username or password", invalidJsonRes.ErrorMessage);

        // 200 OK with valid authenticated_as and permission
        nextResp = FakeHttpMessageHandler.JsonResponse("""{"authenticated_as":"bob","permission":"write"}""", HttpStatusCode.OK);
        var okRes = await provider.AuthenticateAsync(new AuthRequest { Username = "bob", Password = "pw" });
        Assert.True(okRes.Succeeded);
        Assert.Equal("bob", okRes.User?.Username);
        Assert.True(okRes.User?.CanCreate);

        // Network exception
        throwOnSend = true;
        var exRes = await provider.AuthenticateAsync(new AuthRequest { Username = "bob", Password = "pw" });
        Assert.False(exRes.Succeeded);
        Assert.Contains("Could not reach go-flowAPI", exRes.ErrorMessage);
    }

    [Fact]
    public async Task WindowsIntegratedAndCredentialsProviders_ResolveIdentity_Groups_AndAuthenticate()
    {
        string healthJson = """{"status":"ok","authenticated_as":"CORP\\alice","permission":"all"}""";
        HttpStatusCode healthStatus = HttpStatusCode.OK;

        var apiClient = CreateApiClient(new FakeHttpMessageHandler(_ =>
            FakeHttpMessageHandler.JsonResponse(healthJson, healthStatus)));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };

        var winProvider = new WindowsIntegratedUiAuthProvider(apiClient, accessor);
        Assert.Equal("Windows", winProvider.ProviderName);
        Assert.NotEmpty(winProvider.DisplayName);
        Assert.NotEmpty(winProvider.Description);
        Assert.True(winProvider.SupportsAutoLogin);

        var credProvider = new WindowsCredentialsUiAuthProvider(apiClient, accessor);
        Assert.Equal("WindowsCredentials", credProvider.ProviderName);
        Assert.NotEmpty(credProvider.DisplayName);
        Assert.NotEmpty(credProvider.Description);
        Assert.False(credProvider.SupportsAutoLogin);

        // WindowsCredentials requires username & password
        var missingUser = await credProvider.AuthenticateAsync(new AuthRequest { Username = "", Password = "pw" });
        Assert.False(missingUser.Succeeded);
        Assert.Contains("Windows username", missingUser.ErrorMessage);

        var missingPw = await credProvider.AuthenticateAsync(new AuthRequest { Username = "CORP\\alice", Password = "" });
        Assert.False(missingPw.Succeeded);
        Assert.Contains("Windows password is required", missingPw.ErrorMessage);

        // Test GetDefaultDetectedIdentity with env vars and OS fallback
        var origWinUser = Environment.GetEnvironmentVariable("FLOW_WINDOWS_USER");
        var origHostDom = Environment.GetEnvironmentVariable("HOST_USERDOMAIN");
        var origHostUser = Environment.GetEnvironmentVariable("HOST_USERNAME");
        var origGroups = Environment.GetEnvironmentVariable("FLOW_WINDOWS_GROUPS");
        try
        {
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_USER", "ENV_DOM\\env_user");
            Assert.Equal("ENV_DOM\\env_user", WindowsIntegratedUiAuthProvider.GetDefaultDetectedIdentity());

            Environment.SetEnvironmentVariable("FLOW_WINDOWS_USER", null);
            Environment.SetEnvironmentVariable("HOST_USERDOMAIN", "HOST_DOM");
            Environment.SetEnvironmentVariable("HOST_USERNAME", "host_user");
            Assert.Equal("HOST_DOM\\host_user", WindowsIntegratedUiAuthProvider.GetDefaultDetectedIdentity());

            Environment.SetEnvironmentVariable("HOST_USERDOMAIN", null);
            Assert.Equal("host_user", WindowsIntegratedUiAuthProvider.GetDefaultDetectedIdentity());

            Environment.SetEnvironmentVariable("HOST_USERNAME", null);
            var osIdentity = WindowsIntegratedUiAuthProvider.GetDefaultDetectedIdentity();
            Assert.NotEmpty(osIdentity);

            // Authenticate with ambient OS identity + FLOW_WINDOWS_GROUPS
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_GROUPS", "CORP\\GroupA;CORP\\GroupB,GroupC");
            var ambientOk = await winProvider.AuthenticateAsync(new AuthRequest());
            Assert.True(ambientOk.Succeeded);
            Assert.Equal("CORP\\alice", ambientOk.User?.Username);
            Assert.True(ambientOk.User?.IsAdmin);

            // Authenticate with invalid explicit DOMAIN\user + dummy password must fail LogonUser/LDAP validation
            var explicitInvalid = await credProvider.AuthenticateAsync(new AuthRequest
            {
                Username = "CORP\\alice",
                Password = "dummy_password_for_test"
            });
            Assert.False(explicitInvalid.Succeeded);
            Assert.NotNull(explicitInvalid.ErrorMessage);

            // Unauthenticated response from API (missing authenticated_as)
            healthJson = """{"status":"ok"}""";
            var unauth = await winProvider.AuthenticateAsync(new AuthRequest { Username = "__AUTO_HOST__" });
            Assert.False(unauth.Succeeded);
            Assert.Contains("Host Windows Identity", unauth.ErrorMessage);

            // Security check: signing in as a different Windows account without a password must be rejected
            var impersonationAttempt = await winProvider.AuthenticateAsync(new AuthRequest { Username = "CORP\\other_user", Password = "" });
            Assert.False(impersonationAttempt.Succeeded);
            Assert.Contains("password is required to sign in as a different account", impersonationAttempt.ErrorMessage);

            // Offline API response (using ambient identity)
            healthStatus = HttpStatusCode.ServiceUnavailable;
            var offline = await winProvider.AuthenticateAsync(new AuthRequest());
            Assert.False(offline.Succeeded);
            Assert.Contains("Could not authenticate Windows identity with go-flowAPI", offline.ErrorMessage);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_USER", origWinUser);
            Environment.SetEnvironmentVariable("HOST_USERDOMAIN", origHostDom);
            Environment.SetEnvironmentVariable("HOST_USERNAME", origHostUser);
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_GROUPS", origGroups);
        }
    }

    [Fact]
    public async Task WindowsIntegratedProvider_RejectsDifferentAccountWithoutPassword_AndAllowsCurrentAccount()
    {
        var apiClient = CreateApiClient(new FakeHttpMessageHandler(_ =>
            FakeHttpMessageHandler.JsonResponse("""{"status":"ok","authenticated_as":"CORP\\alice","permission":"all"}""")));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var winProvider = new WindowsIntegratedUiAuthProvider(apiClient, accessor);

        // 1. Different account without password must be rejected before calling go-flowAPI
        var impersonation = await winProvider.AuthenticateAsync(new AuthRequest
        {
            Username = "RSYSLAB\\DifferentUser",
            Password = ""
        });
        Assert.False(impersonation.Succeeded);
        Assert.Contains("password is required to sign in as a different account", impersonation.ErrorMessage);

        // 2. Ambient (blank username) passwordless login succeeds
        var ambient = await winProvider.AuthenticateAsync(new AuthRequest());
        Assert.True(ambient.Succeeded);

        // 3. Explicit username matching the current ambient Windows identity succeeds passwordlessly
        var current = WindowsIntegratedUiAuthProvider.GetDefaultDetectedIdentity();
        var sameUser = await winProvider.AuthenticateAsync(new AuthRequest
        {
            Username = current,
            Password = ""
        });
        Assert.True(sameUser.Succeeded);
    }

    [Theory]
    [InlineData("RSYSLAB\\U00001", "RSYSLAB\\U00001", true)]
    [InlineData("rsyslab\\u00001", "RSYSLAB\\U00001", true)]
    [InlineData("U00001", "RSYSLAB\\U00001", true)]
    [InlineData("OTHER\\U00001", "RSYSLAB\\U00001", false)]
    [InlineData("U00001@rsyslab.com", "RSYSLAB\\U00001", false)]
    [InlineData("", "RSYSLAB\\U00001", false)]
    [InlineData("RSYSLAB\\U00001", "", false)]
    public void IsSameWindowsAccount_ValidatesAccountMatching(string candidate, string ambient, bool expected)
    {
        Assert.Equal(expected, WindowsIntegratedUiAuthProvider.IsSameWindowsAccount(candidate, ambient));
    }

    [Theory]
    [InlineData("CN=ETL_Admins,OU=Groups,DC=rsyslab,DC=com", "ETL_Admins")]
    [InlineData("OU=Groups, cn=Flow_Runners ,DC=rsyslab,DC=com", "Flow_Runners")]
    [InlineData("OU=Groups,DC=rsyslab,DC=com", "")]
    [InlineData("   ", "")]
    public void ExtractCnFromDn_ParsesCommonName(string dn, string expected)
    {
        Assert.Equal(expected, WindowsIntegratedUiAuthProvider.ExtractCnFromDn(dn));
    }

    [Fact]
    public void EscapeLdapFilterValue_EscapesSpecialCharacters()
    {
        var escaped = WindowsIntegratedUiAuthProvider.EscapeLdapFilterValue(@"a\b*c(d)e" + '\0');
        Assert.Equal(@"a\5cb\2ac\28d\29e\00", escaped);
    }

    [Fact]
    public void AuthenticateLinuxLdap_ValidatesConfigAndHandlesConnectionFailures()
    {
        var origDc = Environment.GetEnvironmentVariable("AD_DC_HOST");
        var origDom = Environment.GetEnvironmentVariable("AD_DOMAIN");
        var origRealm = Environment.GetEnvironmentVariable("AD_REALM");
        var origBaseDn = Environment.GetEnvironmentVariable("AD_LDAP_BASE_DN");
        var origPort = Environment.GetEnvironmentVariable("AD_LDAP_PORT");

        try
        {
            Environment.SetEnvironmentVariable("AD_DC_HOST", null);
            var noDc = WindowsIntegratedUiAuthProvider.AuthenticateLinuxLdap("RSYSLAB\\alice", "pw", new HashSet<string>());
            Assert.Contains("AD_DC_HOST is not configured", noDc.Error);

            // Point to an unused local port to exercise DOMAIN\user, user@realm, bare user, and LDAPS branches rapidly
            Environment.SetEnvironmentVariable("AD_DC_HOST", "127.0.0.1");
            Environment.SetEnvironmentVariable("AD_DOMAIN", "RSYSLAB");
            Environment.SetEnvironmentVariable("AD_REALM", "RSYSLAB.COM");
            Environment.SetEnvironmentVariable("AD_LDAP_BASE_DN", null);
            Environment.SetEnvironmentVariable("AD_LDAP_PORT", "1");

            var domainRes = WindowsIntegratedUiAuthProvider.AuthenticateLinuxLdap("RSYSLAB\\alice", "pw", new HashSet<string>());
            Assert.NotNull(domainRes.Error);

            var upnRes = WindowsIntegratedUiAuthProvider.AuthenticateLinuxLdap("alice@rsyslab.com", "pw", new HashSet<string>());
            Assert.NotNull(upnRes.Error);

            Environment.SetEnvironmentVariable("AD_LDAP_PORT", "636");
            var bareRes = WindowsIntegratedUiAuthProvider.AuthenticateLinuxLdap("alice", "pw", new HashSet<string>());
            Assert.NotNull(bareRes.Error);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AD_DC_HOST", origDc);
            Environment.SetEnvironmentVariable("AD_DOMAIN", origDom);
            Environment.SetEnvironmentVariable("AD_REALM", origRealm);
            Environment.SetEnvironmentVariable("AD_LDAP_BASE_DN", origBaseDn);
            Environment.SetEnvironmentVariable("AD_LDAP_PORT", origPort);
        }
    }

    [Fact]
    public async Task WindowsIntegratedProvider_LoadsGroupsFile_HydratesNonAdminEffectivePerms_AndShows401Hint()
    {
        var origGroupsFile = Environment.GetEnvironmentVariable("FLOW_WINDOWS_GROUPS_FILE");
        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, "RSYSLAB\\Finance_Devs\nRSYSLAB\\ETL_Runners;GroupZ");
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_GROUPS_FILE", tempFile);

            HttpStatusCode healthCode = HttpStatusCode.OK;
            var handler = new FakeHttpMessageHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/api/v1/health")
                {
                    return healthCode == HttpStatusCode.OK
                        ? FakeHttpMessageHandler.JsonResponse("""{"status":"ok","authenticated_as":"RSYSLAB\\fuser1","permission":"write,template-viewer"}""")
                        : FakeHttpMessageHandler.JsonResponse("""{"error":"unauthorized"}""", healthCode);
                }
                if (path == "/api/v1/permissions/effective")
                {
                    return FakeHttpMessageHandler.JsonResponse("""{"username":"RSYSLAB\\fuser1","global_permission":"write,template-viewer","strict_acl":true,"groups":["RSYSLAB\\Finance_Devs"],"can_write_templates":true,"can_view_all_templates":true,"can_manage_all_templates":false,"pipelines":[{"pipeline":"fin_etl","actions":{"read":true,"execute":true}}]}""");
                }
                return FakeHttpMessageHandler.JsonResponse("{}");
            });

            var apiClient = CreateApiClient(handler);
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            var winProvider = new WindowsIntegratedUiAuthProvider(apiClient, accessor);

            var ok = await winProvider.AuthenticateAsync(new AuthRequest());
            Assert.True(ok.Succeeded);
            Assert.NotNull(ok.User);
            Assert.True(ok.User.CanViewAllTemplates);
            Assert.True(ok.User.CanExecute);
            Assert.Contains("RSYSLAB\\Finance_Devs", ok.User.Groups);

            healthCode = HttpStatusCode.Unauthorized;
            var unauth = await winProvider.AuthenticateAsync(new AuthRequest());
            Assert.False(unauth.Succeeded);
            Assert.Contains("FLOW_WINDOWS_PROXY_SECRET", unauth.ErrorMessage);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_GROUPS_FILE", origGroupsFile);
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task UiAuthenticationService_RefreshPermissions_HandlesInactiveLogout_EffectivePerms_AndPrincipalMatching()
    {
        bool userActive = true;
        var handler = new FakeHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/users")
            {
                return FakeHttpMessageHandler.JsonResponse($$"""
                {
                  "users": [
                    {"username":"OTHERDOM\\alice","permission":"all","is_active":true},
                    {"username":"alice","permission":"write","is_active":{{(userActive ? "true" : "false")}},"groups":["team_a"]}
                  ]
                }
                """);
            }
            if (path == "/api/v1/permissions/effective")
            {
                return FakeHttpMessageHandler.JsonResponse("""
                {
                  "username":"CORP\\alice",
                  "global_permission":"write,template-viewer",
                  "strict_acl":false,
                  "groups":["team_b"],
                  "can_write_templates":true,
                  "can_view_all_templates":true,
                  "can_manage_all_templates":false,
                  "pipelines":[]
                }
                """);
            }
            return FakeHttpMessageHandler.JsonResponse("{}");
        });

        var apiClient = CreateApiClient(handler);
        var provider = new FakeUiAuthProvider
        {
            Handler = _ => Task.FromResult(AuthResult.Success(new AppUser
            {
                Username = "alice@corp.com",
                ApiPermission = "read-only",
                CanRead = true,
                IsActive = true,
                AuthProvider = "ApiBasic"
            }, "ApiBasic"))
        };
        var auth = new UiAuthenticationService([provider], apiClient);

        // Unauthenticated refresh is a no-op
        await auth.RefreshCurrentUserPermissionsAsync();
        Assert.False(auth.IsAuthenticated);

        // Login as alice@corp.com (matches unqualified "alice" row, not OTHERDOM\alice)
        var login = await auth.LoginAsync("alice@corp.com", "pw");
        Assert.True(login.Succeeded);

        // TryAutoLoginAsync returns existing authenticated user
        var already = await auth.TryAutoLoginAsync();
        Assert.True(already.Succeeded);

        // Refresh merges DB user + effective permissions
        await auth.RefreshCurrentUserPermissionsAsync();
        Assert.True(auth.CurrentUser!.CanViewAllTemplates);
        Assert.Contains("team_a", auth.CurrentUser.Groups);
        Assert.Contains("team_b", auth.CurrentUser.Groups);

        // Inactive user triggers automatic logout
        userActive = false;
        await auth.RefreshCurrentUserPermissionsAsync();
        Assert.False(auth.IsAuthenticated);
    }

    [Theory]
    [InlineData("U00001@RSYSLAB.COM", "RSYSLAB", "RSYSLAB.COM", "RSYSLAB\\U00001")]
    [InlineData("fuser1@OTHER.LOCAL", "RSYSLAB", "RSYSLAB.COM", "OTHER\\fuser1")]
    [InlineData("RSYSLAB\\U00001", "RSYSLAB", "RSYSLAB.COM", "RSYSLAB\\U00001")]
    [InlineData("", "RSYSLAB", "RSYSLAB.COM", "")]
    public void NormalizeKerberosPrincipal_ConvertsUpnToDomainUser(
        string input, string adDomain, string adRealm, string expected)
    {
        var origDom = Environment.GetEnvironmentVariable("AD_DOMAIN");
        var origRealm = Environment.GetEnvironmentVariable("AD_REALM");
        try
        {
            Environment.SetEnvironmentVariable("AD_DOMAIN", adDomain);
            Environment.SetEnvironmentVariable("AD_REALM", adRealm);
            Assert.Equal(expected, WindowsIntegratedUiAuthProvider.NormalizeKerberosPrincipal(input));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AD_DOMAIN", origDom);
            Environment.SetEnvironmentVariable("AD_REALM", origRealm);
        }
    }

    [Fact]
    public async Task WindowsIntegratedProvider_PrefersAuthenticatedHttpContextNegotiatePrincipalOverEnvFallback()
    {
        var origWinUser = Environment.GetEnvironmentVariable("FLOW_WINDOWS_USER");
        var origDom = Environment.GetEnvironmentVariable("AD_DOMAIN");
        var origRealm = Environment.GetEnvironmentVariable("AD_REALM");
        try
        {
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_USER", "RSYSLAB\\SVC_FLOW_UI");
            Environment.SetEnvironmentVariable("AD_DOMAIN", "RSYSLAB");
            Environment.SetEnvironmentVariable("AD_REALM", "RSYSLAB.COM");

            string? sentHeaderUser = null;
            var handler = new FakeHttpMessageHandler(req =>
            {
                if (req.Headers.TryGetValues("X-Flow-Windows-User", out var vals))
                {
                    sentHeaderUser = vals.FirstOrDefault();
                }
                return FakeHttpMessageHandler.JsonResponse("""{"status":"ok","authenticated_as":"RSYSLAB\\U00001","permission":"all"}""");
            });

            var httpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(
                    new System.Security.Claims.ClaimsIdentity(
                    [
                        new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "U00001@RSYSLAB.COM"),
                        new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "RSYSLAB\\ETL_Admins")
                    ], "Cookies"))
            };

            var apiClient = CreateApiClient(handler);
            var accessor = new HttpContextAccessor { HttpContext = httpContext };
            var winProvider = new WindowsIntegratedUiAuthProvider(apiClient, accessor);

            var res = await winProvider.AuthenticateAsync(new AuthRequest());
            Assert.True(res.Succeeded);
            Assert.Equal("RSYSLAB\\U00001", sentHeaderUser);
            Assert.Equal("RSYSLAB\\U00001", res.User?.Username);
            Assert.Contains("RSYSLAB\\ETL_Admins", res.User!.Groups);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOW_WINDOWS_USER", origWinUser);
            Environment.SetEnvironmentVariable("AD_DOMAIN", origDom);
            Environment.SetEnvironmentVariable("AD_REALM", origRealm);
        }
    }

    [Fact]
    public void AppConfig_ResolvesUrlsAndSchemesFromEnvironment()
    {
        var origUrl = Environment.GetEnvironmentVariable(AppConfig.EnvApiUrl);
        var origHost = Environment.GetEnvironmentVariable(AppConfig.EnvApiHost);
        var origPort = Environment.GetEnvironmentVariable(AppConfig.EnvApiPort);
        var origScheme = Environment.GetEnvironmentVariable(AppConfig.EnvUiScheme);

        var resolveUrlMethod = typeof(AppConfig).GetMethod("ResolveApiBaseUrl", BindingFlags.Static | BindingFlags.NonPublic)!;
        var resolveSchemeMethod = typeof(AppConfig).GetMethod("ResolveUiScheme", BindingFlags.Static | BindingFlags.NonPublic)!;

        try
        {
            Environment.SetEnvironmentVariable(AppConfig.EnvApiUrl, "http://api.local:9000/");
            Assert.Equal("http://api.local:9000", (string)resolveUrlMethod.Invoke(null, null)!);

            Environment.SetEnvironmentVariable(AppConfig.EnvApiUrl, null);
            Environment.SetEnvironmentVariable(AppConfig.EnvApiHost, "myhost");
            Environment.SetEnvironmentVariable(AppConfig.EnvApiPort, "8085");
            Assert.Equal("http://myhost:8085", (string)resolveUrlMethod.Invoke(null, null)!);

            Environment.SetEnvironmentVariable(AppConfig.EnvApiHost, "https://securehost/");
            Environment.SetEnvironmentVariable(AppConfig.EnvApiPort, "");
            Assert.Equal("https://securehost", (string)resolveUrlMethod.Invoke(null, null)!);

            Environment.SetEnvironmentVariable(AppConfig.EnvUiScheme, "http");
            Assert.Equal("http", (string)resolveSchemeMethod.Invoke(null, null)!);

            Environment.SetEnvironmentVariable(AppConfig.EnvUiScheme, "https");
            Assert.Equal("https", (string)resolveSchemeMethod.Invoke(null, null)!);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppConfig.EnvApiUrl, origUrl);
            Environment.SetEnvironmentVariable(AppConfig.EnvApiHost, origHost);
            Environment.SetEnvironmentVariable(AppConfig.EnvApiPort, origPort);
            Environment.SetEnvironmentVariable(AppConfig.EnvUiScheme, origScheme);
        }
    }

    private sealed class ConfigurableHttpClientFactory : IHttpClientFactory
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public ConfigurableHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public HttpClient CreateClient(string name) =>
            new(new FakeHttpMessageHandler(_responder))
            {
                BaseAddress = new Uri("http://localhost:8080/")
            };
    }
}
