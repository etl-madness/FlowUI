# FlowUI & `go-flowAPI` Environment Variables Reference

Complete reference of environment variables across **FlowUI** and **go-flowAPI** (including TLS/mTLS, JWT/SSO assertion exchange, Docker Compose, and the Kerberos/AD sidecar).

---

## 1. Core Connection, Hosting, TLS/mTLS & Runtime

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `FLOW_API_URL` | **FlowUI** | Conditional *(either this or `FLOW_API_HOST`)* | Full base URL of `go-flowAPI` (e.g., `https://flow-api.example.com:8443` or `http://localhost:5180`). Takes precedence over `FLOW_API_HOST` + `FLOW_API_PORT`. |
| `FLOW_API_HOST` | **FlowUI** | Conditional *(if `FLOW_API_URL` unset)* | Hostname or scheme+host of `go-flowAPI` (e.g., `http://host.docker.internal`). |
| `FLOW_API_PORT` | **FlowUI** | No | Port combined with `FLOW_API_HOST` (e.g., `5180`). |
| `FLOW_API_CA_CERT_PATH` | **FlowUI** | No | Path to custom Root/Intermediate CA PEM bundle trusted when calling `go-flowAPI` over HTTPS. |
| `FLOW_API_CLIENT_CERT_PATH` | **FlowUI** | No | Path to mTLS client certificate (`.pfx`/`.p12` or `.pem`) presented to `go-flowAPI`. |
| `FLOW_API_CLIENT_KEY_PATH` | **FlowUI** | Conditional *(if PEM client cert)* | Path to PEM client private key paired with `FLOW_API_CLIENT_CERT_PATH`. |
| `FLOW_API_CLIENT_CERT_PASSWORD` | **FlowUI** | No | Password for `.pfx` or encrypted PEM mTLS client key. |
| `ASPNETCORE_URLS` | **FlowUI** | No | Explicit Kestrel listen URL(s) (e.g., `http://+:5185`). Overrides `FLOW_UI_PORT` / `FLOW_UI_SCHEME`. |
| `ASPNETCORE_ENVIRONMENT` | **FlowUI** | No *(default: `Production`)* | ASP.NET Core environment (`Production` or `Development`). |
| `DOTNET_RUNNING_IN_CONTAINER` | **FlowUI** | No *(auto-set in Docker)* | When `true` and `ASPNETCORE_URLS` is unset, binds `FLOW_UI_PORT` to `0.0.0.0` instead of `localhost`. |
| `FLOW_UI_PORT` | **FlowUI** | No | UI listen port when `ASPNETCORE_URLS` is unset (e.g., `5185`). |
| `FLOW_UI_SCHEME` | **FlowUI** | No *(default: `https`)* | Scheme (`http` or `https`) used with `FLOW_UI_PORT` when `ASPNETCORE_URLS` is unset. |
| `FLOW_UI_HOST` | **FlowUI** | No *(default: `localhost`; `0.0.0.0` in containers)* | Bind host used with `FLOW_UI_PORT` when `ASPNETCORE_URLS` is unset. Set to `0.0.0.0` for remote access. |
| `FLOW_UI_CERT_PATH` | **FlowUI** | No | HTTPS server certificate for Kestrel (`.pfx`/`.p12` or PEM). Falls back to `FLOW_API_CLIENT_CERT_PATH` / `FLOW_API_CLIENT_KEY_PATH` when unset. Without any certificate, Kestrel uses the ASP.NET Core dev certificate, which fails on servers. |
| `FLOW_UI_KEY_PATH` | **FlowUI** | No | PEM private key for `FLOW_UI_CERT_PATH`. |
| `FLOW_UI_CERT_PASSWORD` | **FlowUI** | No | Password for a `.pfx` or an encrypted PEM key. |
| `FLOW_UI_ENV_FILE` | **FlowUI** | No | Path to a `KEY=VALUE` env file loaded at startup (alternative to `--env-file`). |
| `FLOW_API_DSN` | **go-flowAPI** | **Yes** *(unless passed via `-dsn`)* | Primary database connection string (SQL Server, PostgreSQL, MySQL, SQLite, or Oracle). |
| `FLOW_API_ADDR` | **go-flowAPI** | No *(default: `:8080`)* | HTTP/HTTPS listen address (e.g., `:8443`, `:5180`, `127.0.0.1:8080`). |
| `PORT` | **go-flowAPI** | No | Fallback listen port (used only if `FLOW_API_ADDR` and `-addr` are unset). |
| `FLOW_API_TLS_CERT` | **go-flowAPI** | No | Server TLS certificate PEM path (alternative to `-tls-cert`; enables native HTTPS). |
| `FLOW_API_TLS_KEY` | **go-flowAPI** | Conditional *(required with `FLOW_API_TLS_CERT`)* | Server TLS private key PEM path (alternative to `-tls-key`). |
| `FLOW_API_TLS_CLIENT_CA` | **go-flowAPI** | No | Client CA PEM bundle for mTLS verification (enforced on `/api/v1/auth/sso-exchange`, or globally when `FLOW_API_TLS_REQUIRE_CLIENT_CERT=true`). |
| `FLOW_API_TLS_REQUIRE_CLIENT_CERT` | **FlowAPI** | No *(default: `false`)* | Require verified mTLS client certificates on all API endpoints (`true`/`false`). |
| `FLOW_API_TLS_MIN_VERSION` | **FlowAPI** | No *(default: `1.2`)* | Minimum TLS version (`1.2` or `1.3`). HSTS is emitted automatically over TLS. |
| `FLOW_API_TLS_SSO_ALLOWED_CNS` / `FLOW_API_TLS_SSO_ALLOWED_THUMBPRINTS` | **FlowAPI** | No | Comma-separated leaf CNs/SANs or SHA-256 thumbprints allowed to call `/api/v1/auth/sso-exchange`. |
| `FLOW_API_TLS_ALLOWED_CLIENT_CNS` | **FlowAPI** | No | Comma-separated leaf CNs/SANs allowed for all mTLS client certs. |
| `FLOW_API_TLS_CRL_PATH` / `FLOW_API_TLS_REVOKED_SERIALS` | **FlowAPI** | No | X.509 CRL file path (auto-reloaded on mtime change) and/or comma-separated revoked hex serials. |
| `FLOW_API_LOGIN_RATE_LIMIT` / `FLOW_API_LOGIN_RATE_WINDOW` | **FlowAPI** | No *(default: `10` / `1m`)* | Per-IP and per-username rate limiting on `/api/v1/auth/login` and `/api/v1/auth/sso-exchange`. |
| `FLOW_API_DISABLE_SWAGGER` | **FlowAPI** | No *(default: `false`)* | Disables public `/swagger`, `/docs`, and `/api/v1/openapi.json` endpoints (`404`). |
| `FLOW_API_DATA_DIR` | **go-flowAPI** | No | Base directory for per-job sandboxed pipeline execution workspaces (alternative to `-data-dir`). |
| `FLOW_API_ENV_FILE` | **go-flowAPI** | No | Path to a `KEY=VALUE` env file loaded at startup (alternative to `-env-file`). |
| `FLOW_API_LOG_FILE` | **go-flowAPI** | No | File path for daemon log output (alternative to `-log-file`). |
| `FLOW_API_DEBUG` | **go-flowAPI** | No *(default: `false`)* | Enables verbose debug logging (`true`/`false`). |
| `FLOW_TABLES_CONFIG` | **go-flowAPI** | No | Path to JSON/YAML table/schema name override file (alternative to `-tables-config`). |
| `FLOW_EXTRA_LDFLAGS` | **go-flowAPI** *(build-time)* | No | Extra Go linker flags passed during Docker/package builds (e.g., `-X github.com/etl-madness/flow.DefaultSchema=etl`). Not used by FlowUI. |

---

## 2. Authentication, Session Tokens, SSO, RBAC, Crypto & Bootstrap

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `FLOW_UI_AUTH_MODE` | **FlowUI** | No *(default: `ApiBasic`)* | Default UI login provider: `ApiBasic`, `Windows` (Browser SSO + AD fallback), or `WindowsCredentials` (AD username + password). |
| `FLOW_UI_NEGOTIATE_SSO` | **FlowUI** | No *(default: `true`)* | Enables ASP.NET Core HTTP Negotiate (`/auth/negotiate` Kerberos/SPNEGO/NTLM) and displays the **Browser Windows SSO** button. |
| `FLOW_UI_SSO_KEY_ID` | **FlowUI** | No | Optional JWS `kid` header emitted when signing 30s SSO assertions (`aud = "FlowAPI"`) for multi-key rotation. |
| `FLOW_UI_SSO_PRIVATE_KEY` / `FLOW_UI_SSO_PRIVATE_KEY_FILE` | **FlowUI** | Conditional *(required for Browser `Negotiate` SSO)* | `ECDSA P-256` (`ES256`) PKCS#8 private key PEM (or Base64 PEM) generated via `FlowAPI -gen-sso-keys` used to sign 30s single-use Browser SSO assertions. |
| `FLOW_UI_SSO_PUBLIC_KEY` / `FLOW_UI_SSO_PUBLIC_KEY_FILE` | **FlowAPI** | Conditional *(required for `/api/v1/auth/sso-exchange`)* | Matching `ECDSA P-256` (`ES256`) or `Ed25519` public key PEM (or Base64 PEM) verifying `FlowUI` Browser SSO assertions. |
| `FLOW_UI_SSO_PUBLIC_KEYS` / `FLOW_UI_SSO_PUBLIC_KEYS_FILE` | **FlowAPI** | No | JSON map `{"<kid>":"<pem-or-b64>", ...}` enabling zero-downtime key rotation and per-UI-node SSO keypairs. |
| `FLOW_API_JWT_SECRET` | **go-flowAPI** | No *(ephemeral CSPRNG if unset)* | Secret key used to sign `HS256` session Bearer JWTs (`/api/v1/auth/login` and `/api/v1/auth/sso-exchange`). Set explicitly for multi-instance or restart persistence. |
| `FLOW_API_TOKEN_TTL` | **go-flowAPI** | No *(default: `1h`)* | Expiration lifetime of issued session Bearer JWTs (e.g., `30m`, `1h`, `8h`). |
| `FLOW_AD_CACHE_TTL` | **go-flowAPI** | No *(default: `2m`)* | TTL for cached Active Directory user active-status and nested group resolution (`0` disables caching). |
| `FLOW_API_BASIC_AUTH` | **FlowUI** | No | Optional Base64 `user:password` pre-auth header when `FLOW_UI_AUTH_MODE=Windows`. |
| `FLOW_UI_ADMIN_USER` | **FlowUI** *(compose/hint)* | No | Optional bootstrap admin username hint. |
| `FLOW_UI_ADMIN_PASSWORD` | **FlowUI** *(compose/hint)* | No | Optional bootstrap admin password hint. |
| `FLOW_API_STRICT_ACL` | **go-flowAPI** | No *(default: `true`)* | Enforces default-strict per-pipeline ACLs for all non-`all` users. |
| `FLOW_SECURE_KEY` / `SECURE_KEY` | **go-flowAPI** | No | Default AES-256-GCM passphrase for `FLOWENC:v1:` encrypted artifacts (`FLOW_SECURE_KEY` takes precedence). |
| `FLOW_API_BOOTSTRAP_USER` | **go-flowAPI** | No | One-time startup admin username to seed in `dbo.flow_api_users`. |
| `FLOW_API_BOOTSTRAP_PASS` | **go-flowAPI** | No *(required if `BOOTSTRAP_USER` set)* | Password for the one-time bootstrap user. |
| `FLOW_API_BOOTSTRAP_PERM` | **go-flowAPI** | No *(default: `all`)* | Role assigned to the one-time bootstrap user. |

---

## 3. Active Directory, GSSAPI LDAP & Kerberos

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `AD_DC_HOST` | **go-flowAPI** *(Unix/Docker + `krb5-sidecar`)* | Conditional *(mandatory on Linux/FreeBSD to resolve nested AD groups via GSSAPI `ldapsearch`)* | Domain Controller hostname (e.g., `dc1.example.com`). |
| `AD_DOMAIN` | **Both** | No *(default: `HOST_USERDOMAIN` / derived from `AD_REALM`)* | NetBIOS domain prefix (e.g., `EXAMPLE`) prepended to bare usernames and resolved AD groups. |
| `AD_REALM` | **Both** | Conditional *(mandatory on Unix/Docker for Kerberos/keytab)* | Uppercase Kerberos realm (e.g., `EXAMPLE.COM`). |
| `AD_LDAP_BASE_DN` | **go-flowAPI** *(Unix/Docker + `krb5-sidecar`)* | No *(auto-derived from `AD_REALM` if unset)* | LDAP search base DN (e.g., `DC=example,DC=com`) for nested AD group lookup (`LDAP_MATCHING_RULE_IN_CHAIN`). |
| `AD_LDAP_PORT` / `AD_LDAP_TLS` | **go-flowAPI** *(Unix/Docker)* | No *(default: `389` SASL GSSAPI)* | Set `AD_LDAP_PORT=636` or `AD_LDAP_TLS=true` to use `ldaps://` with GSSAPI. |
| `AD_USER` | **go-flowAPI** *(krb5 sidecar / refresh script / keytab)* | Conditional *(for Kerberos sidecar/refresh)* | AD service account `sAMAccountName` (e.g., `SVC_FLOW_API`) used for `kinit` TGT acquisition. |
| `AD_PASSWORD` | **go-flowAPI** *(krb5 sidecar / refresh script)* | Conditional *(if not using a keytab)* | AD service account password for `kinit`. |
| `KRB5CCNAME` | **go-flowAPI** *(+ `go-flow` / sidecar)* | Conditional *(for Unix Kerberos SQL & GSSAPI LDAP)* | Path to MIT `FILE:` Kerberos credential cache (e.g., `/krb5cache/krb5cc_1000`). |
| `KRB5_CONFIG` | **Both** *(Unix/Docker)* | Conditional *(for Unix Kerberos)* | Path to `krb5.conf` (e.g., `/etc/krb5.conf`). |
| `KRB5_KTNAME` | **Both** *(Unix/Docker)* | Conditional *(required on Unix/Docker to accept inbound `Authorization: Negotiate` SPNEGO tickets)* | Path to Kerberos `.keytab` file containing `HTTP/<host>@REALM` SPN keys (and/or service principal keys). |
| `KRB5_RENEW_INTERVAL_SEC` | **go-flowAPI** *(krb5 sidecar / refresh script)* | No *(default: `14400`)* | Ticket renewal interval in seconds. |

---

## 4. OS / Telemetry Fallback Variables (Auto-Provided by OS)

| Environment Variable | Used By | Mandatory? | Purpose |
| :--- | :--- | :--- | :--- |
| `USER`, `USERNAME`, `USERDOMAIN` | **go-flowAPI** | No *(OS-provided)* | Fallback host telemetry user capture (`telemetry.go`). |
| `HOSTNAME`, `COMPUTERNAME` | **go-flowAPI** | No *(OS-provided)* | Recorded as execution hostname in pipeline run telemetry (`telemetry.go`). |
| `GOPATH` | **go-flowAPI** | No *(OS-provided)* | Passed through to script/Go subprocess environments during pipeline execution (`executor.go`). |
