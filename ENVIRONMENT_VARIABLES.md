# FlowUI & `go-flowAPI` Environment Variables Reference

Complete reference of environment variables across **FlowUI** and **go-flowAPI** (including Docker Compose and the Kerberos/AD sidecar).

---

## 1. Core Connection, Hosting & Runtime

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `FLOW_API_URL` | **FlowUI** | Conditional *(either this or `FLOW_API_HOST`)* | Full base URL of `go-flowAPI` (e.g., `http://localhost:5180`). Takes precedence over `FLOW_API_HOST` + `FLOW_API_PORT`. |
| `FLOW_API_HOST` | **FlowUI** | Conditional *(if `FLOW_API_URL` unset)* | Hostname or scheme+host of `go-flowAPI` (e.g., `http://host.docker.internal`). |
| `FLOW_API_PORT` | **FlowUI** | No | Port combined with `FLOW_API_HOST` (e.g., `5180`). |
| `ASPNETCORE_URLS` | **FlowUI** | No | Explicit Kestrel listen URL(s) (e.g., `http://+:5185`). Overrides `FLOW_UI_PORT` / `FLOW_UI_SCHEME`. |
| `ASPNETCORE_ENVIRONMENT` | **FlowUI** | No *(default: `Production`)* | ASP.NET Core environment (`Production` or `Development`). |
| `DOTNET_RUNNING_IN_CONTAINER` | **FlowUI** | No *(auto-set in Docker)* | When `true` and `ASPNETCORE_URLS` is unset, binds `FLOW_UI_PORT` to `0.0.0.0` instead of `localhost`. |
| `FLOW_UI_PORT` | **FlowUI** | No | UI listen port when `ASPNETCORE_URLS` is unset (e.g., `5185`). |
| `FLOW_UI_SCHEME` | **FlowUI** | No *(default: `https`)* | Scheme (`http` or `https`) used with `FLOW_UI_PORT` when `ASPNETCORE_URLS` is unset. |
| `FLOW_UI_ENV_FILE` | **FlowUI** | No | Path to a `KEY=VALUE` env file loaded at startup (alternative to `--env-file`). |
| `FLOW_API_DSN` | **go-flowAPI** | **Yes** *(unless passed via `-dsn`)* | Primary database connection string (SQL Server, PostgreSQL, MySQL, SQLite, or Oracle). |
| `FLOW_API_ADDR` | **go-flowAPI** | No *(default: `:8080`)* | HTTP listen address (e.g., `:5180`, `127.0.0.1:8080`). |
| `PORT` | **go-flowAPI** | No | Fallback listen port (used only if `FLOW_API_ADDR` and `-addr` are unset). |
| `FLOW_API_DATA_DIR` | **go-flowAPI** | No | Base directory for per-job sandboxed pipeline execution workspaces (alternative to `-data-dir`). |
| `FLOW_API_ENV_FILE` | **go-flowAPI** | No | Path to a `KEY=VALUE` env file loaded at startup (alternative to `-env-file`). |
| `FLOW_API_LOG_FILE` | **go-flowAPI** | No | File path for daemon log output (alternative to `-log-file`). |
| `FLOW_API_DEBUG` | **go-flowAPI** | No *(default: `false`)* | Enables verbose debug logging (`true`/`false`). |
| `FLOW_TABLES_CONFIG` | **go-flowAPI** | No | Path to JSON/YAML table/schema name override file (alternative to `-tables-config`). |
| `FLOW_EXTRA_LDFLAGS` | **go-flowAPI** *(build-time)* | No | Extra Go linker flags passed during Docker/package builds (e.g., `-X github.com/etl-madness/flow.DefaultSchema=etl`). Not used by FlowUI. |

---

## 2. Authentication, RBAC, Crypto & Bootstrap

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `FLOW_UI_AUTH_MODE` | **FlowUI** | No *(default: `ApiBasic`)* | Default UI login provider: `ApiBasic`, `Windows`, or `WindowsCredentials`. |
| `FLOW_UI_NEGOTIATE_SSO` | **FlowUI** | No *(default: `false`)* | When `true`, enables ASP.NET Core HTTP Negotiate (Kerberos/SPNEGO/NTLM) via `/auth/negotiate` and shows the **Browser Windows SSO** button so domain-joined Windows browsers sign in passwordlessly as the browser's own AD account. |
| `FLOW_API_BASIC_AUTH` | **FlowUI** | No | Optional Base64 `user:password` service token sent automatically only when `FLOW_UI_AUTH_MODE=Windows`. |
| `FLOW_UI_ADMIN_USER` | **FlowUI** *(compose/hint)* | No | Optional bootstrap admin username hint. |
| `FLOW_UI_ADMIN_PASSWORD` | **FlowUI** *(compose/hint)* | No | Optional bootstrap admin password hint. |
| `FLOW_WINDOWS_PROXY_SECRET` | **Both** | Conditional *(required for proxied Windows/AD headers)* | Shared secret sent by FlowUI in `X-Flow-Proxy-Secret` and verified by `go-flowAPI` before trusting `X-Flow-Windows-User` / `X-Flow-Windows-Groups`. |
| `FLOW_AUTO_HOST_ALLOWED_HOSTS` / `FLOW_AUTO_HOST_ALLOWED_IPS` | **go-flowAPI** | No *(default: loopback only)* | Comma/semicolon-separated IPs, CIDRs (`172.16.0.0/12`), FQDNs (`flowui.k8s.example.com`, re-resolved every 60s for rotating IPs), wildcard PTR suffixes (`*.k8s.example.com`), or `*` permitted to use `__AUTO_HOST__` (still requires `FLOW_WINDOWS_PROXY_SECRET`). |
| `FLOW_API_STRICT_ACL` | **go-flowAPI** | No *(default: `true`)* | Enforces default-strict per-pipeline ACLs for all non-`all` users. |
| `FLOW_SECURE_KEY` / `SECURE_KEY` | **go-flowAPI** | No | Default AES-256-GCM passphrase for `FLOWENC:v1:` encrypted artifacts (`FLOW_SECURE_KEY` takes precedence). |
| `FLOW_API_BOOTSTRAP_USER` | **go-flowAPI** | No | One-time startup admin username to seed in `dbo.flow_api_users`. |
| `FLOW_API_BOOTSTRAP_PASS` | **go-flowAPI** | No *(required if `BOOTSTRAP_USER` set)* | Password for the one-time bootstrap user. |
| `FLOW_API_BOOTSTRAP_PERM` | **go-flowAPI** | No *(default: `all`)* | Role assigned to the one-time bootstrap user. |

---

## 3. Active Directory, LDAP & Kerberos (`Windows` / `WindowsCredentials` / Sidecar)

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `AD_DC_HOST` | **Both** *(FlowUI Linux LDAP + `krb5-sidecar`)* | Conditional *(mandatory in FlowUI on Linux for `WindowsCredentials` LDAP login; used by sidecar for `ldapsearch`)* | Domain Controller hostname (e.g., `dc1.rsyslab.com`). |
| `AD_DOMAIN` | **Both** *(FlowUI Linux LDAP + `krb5-sidecar`)* | No *(default: `RSYSLAB` / `HOST_USERDOMAIN`)* | NetBIOS domain prefix (e.g., `RSYSLAB`) prepended to bare usernames and resolved AD groups. |
| `AD_REALM` | **Both** *(FlowUI Linux LDAP + `go-flowAPI`/sidecar)* | Conditional *(mandatory for Kerberos/keytab)* | Uppercase Kerberos realm (e.g., `RSYSLAB.COM`). |
| `AD_LDAP_BASE_DN` | **Both** *(FlowUI Linux LDAP + `krb5-sidecar`)* | No *(auto-derived from `AD_REALM` if unset)* | LDAP search base DN (e.g., `DC=rsyslab,DC=com`) for nested AD group lookup. |
| `AD_LDAP_PORT` | **FlowUI** *(Linux LDAP)* | No *(default: `389`)* | LDAP port used by FlowUI on Linux when validating AD credentials. |
| `AD_USER` | **go-flowAPI** *(krb5 sidecar / refresh script / keytab)* | Conditional *(mandatory for Kerberos sidecar/keytab)* | AD service account `sAMAccountName` (e.g., `SVC_FLOW_API`) used for `kinit` and LDAP group sync. **Not used by FlowUI.** |
| `AD_PASSWORD` | **go-flowAPI** *(krb5 sidecar only)* | Conditional *(if not using a keytab)* | AD password used by `krb5-sidecar` for `kinit`. **Not used by FlowUI.** |
| `AD_GROUPS` | **go-flowAPI** *(compose/sidecar)* | No | Optional static comma-separated AD groups passed into `FLOW_WINDOWS_GROUPS`. |
| `FLOW_WINDOWS_USER` | **Both** | No | Explicit `DOMAIN\user` identity override for `Windows` auto-login (FlowUI) or `__AUTO_HOST__` resolution (`go-flowAPI`). |
| `FLOW_WINDOWS_GROUPS` | **Both** | No | Comma/semicolon/newline-separated AD group list override. |
| `FLOW_WINDOWS_GROUPS_FILE` | **Both** | No | Path to file containing resolved AD groups (e.g., `/krb5cache/ad-groups.txt` written by `krb5-sidecar`). |
| `HOST_USERDOMAIN` / `HOST_USERNAME` | **Both** | No | Fallback domain/username when running in containers where OS identity is `app`/`root`. |
| `KRB5CCNAME` | **go-flowAPI** *(+ `go-flow` / sidecar)* | Conditional *(for Kerberos SQL auth via ticket cache)* | Path to MIT `FILE:` Kerberos credential cache (e.g., `/krb5cache/krb5cc_1000`). |
| `KRB5_CONFIG` | **go-flowAPI** *(+ `go-flow` / sidecar)* | Conditional *(for Kerberos SQL auth)* | Path to `krb5.conf` (e.g., `/etc/krb5.conf`). |
| `KRB5_KTNAME` | **go-flowAPI** *(+ `go-flow` / sidecar)* | Conditional *(for unattended keytab auth)* | Path to Kerberos `.keytab` file. |
| `KRB5_RENEW_INTERVAL_SEC` | **go-flowAPI** *(krb5 sidecar only)* | No *(default: `14400`)* | Ticket & AD group renewal interval in seconds. |

---

## 4. OS / Telemetry Fallback Variables (Auto-Provided by OS)

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `USER`, `USERNAME`, `USERDOMAIN` | **go-flowAPI** | No *(OS-provided)* | Fallback host identity and telemetry user capture (`telemetry.go`, `auth.go`). |
| `HOSTNAME`, `COMPUTERNAME` | **go-flowAPI** | No *(OS-provided)* | Recorded as execution hostname in pipeline run telemetry (`telemetry.go`). |
| `GOPATH` | **go-flowAPI** | No *(OS-provided)* | Passed through to script/Go subprocess environments during pipeline execution (`executor.go`). |
