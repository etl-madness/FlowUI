# Running `FlowUI` on FreeBSD with `go-flowAPI` & Active Directory Integration

This guide explains how to run **`FlowUI` (Flow Builder Studio)** natively on FreeBSD alongside **`go-flowAPI`** configured per [`go-flowAPI/docs/FREEBSD_API_AD_INTEGRATION_GUIDE.md`](../go-flowAPI/docs/FREEBSD_API_AD_INTEGRATION_GUIDE.md), both interactively in a shell and as the FreeBSD `rc.d` background service (`flow_ui`).

Testing was performed on FreeBSD 15.x (`amd64`).

**Note:** Replace the placeholders below with your actual environment values (matching your `go-flowAPI` setup):
- Replace `EXAMPLE` and `EXAMPLE.COM` with your Active Directory NetBIOS domain and Kerberos realm.
- Replace `DC1.EXAMPLE.com` with your Active Directory Domain Controller hostname.
- Replace `SVC_FLOW_API` with your AD service account (if used).
- Replace `<SHARED_PROXY_SECRET>` with a strong random hex secret shared between `go-flowAPI` and `FlowUI`.

---

## 1. Prerequisites on FreeBSD

1. **`go-flowAPI` running on FreeBSD** (default port `:5180` in `FREEBSD_API_AD_INTEGRATION_GUIDE.md`) and healthy:
   ```sh
   curl -s http://localhost:5180/api/v1/health
   ```
2. **Install the `.NET 10` runtime** via `pkg`:
   - On FreeBSD, the `flow-ui` package publishes as a framework-dependent `.NET 10` application and requires the FreeBSD `dotnet` package.
   - `FlowUI` uses a 100% pure-C# LDAPv3 client (`Novell.Directory.Ldap.NETStandard`), so no native `libldap` or `openldap26-client` package is required for `FlowUI` itself.
   ```sh
   sudo pkg install dotnet
   ```
3. **Verify `/etc/krb5.conf` and DNS/network reachability** to `DC1.EXAMPLE.com` (TCP `389` for LDAP, or `636` for LDAPS) as configured in Section 2 of `FREEBSD_API_AD_INTEGRATION_GUIDE.md`.

---

## 2. Configure Shared `FLOW_WINDOWS_PROXY_SECRET` on `go-flowAPI`

When users sign in to `FlowUI` with Active Directory credentials (`WindowsCredentials` or `Windows`), `FlowUI` validates the user's AD password directly against `DC1.EXAMPLE.com` via LDAP and forwards the verified `X-Flow-Windows-User` and `X-Flow-Windows-Groups` headers to `go-flowAPI`.

Generate a shared secret once:
```sh
openssl rand -hex 32
```

Add the **exact same** `FLOW_WINDOWS_PROXY_SECRET` to `/usr/local/etc/go-flow-api/go-flow-api.env` (and optionally `FLOW_AUTO_HOST_ALLOWED_HOSTS` if remote Docker hosts or Kubernetes clusters with rotating IPs will call `go-flowAPI` using `__AUTO_HOST__`):
```dotenv
FLOW_WINDOWS_PROXY_SECRET="<SHARED_PROXY_SECRET>"
# Optional: allow __AUTO_HOST__ from remote Docker/Kubernetes hosts (IPs, CIDRs, FQDNs re-resolved every 60s, *.domain.com PTR, or "*")
# FLOW_AUTO_HOST_ALLOWED_HOSTS="172.16.0.0/12,flowui.k8s.EXAMPLE.com,*.k8s.EXAMPLE.com"
```

Then restart `go_flow_api`:
```sh
sudo service go_flow_api restart
```

> **Note:** `FlowUI` does **not** need `AD_USER`, `AD_PASSWORD`, `KRB5CCNAME`, or `KRB5_KTNAME` — Kerberos SQL Server authentication is handled exclusively by `go-flowAPI`. See [`ENVIRONMENT_VARIABLES.md`](../ENVIRONMENT_VARIABLES.md) for the full variable breakdown.

---

## 3. Build or Install the FreeBSD `flow-ui` Package

Build the `.pkg` directly on FreeBSD from the `flowUI` repository root:
```sh
FREEBSD_MAJOR=15 sh ./packaging/scripts/build-freebsd-pkg.sh amd64
```

Install the generated package (creates the unprivileged `flowui` user/group, `/opt/flow-ui`, `/usr/local/etc/rc.d/flow_ui`, `/var/db/flow-ui`, `/var/log/flow-ui`, and seeds `/usr/local/etc/flow-ui/flow-ui.env`):
```sh
sudo pkg add ./packaging/dist/flow-ui-*-freebsd-amd64.pkg
```

---

## 4. Option A: Interactive Execution in a FreeBSD Shell

Useful for initial testing before enabling the `rc.d` service:

```sh
export ASPNETCORE_ENVIRONMENT="Production"
export ASPNETCORE_URLS="http://0.0.0.0:5185"
export FLOW_API_URL="http://localhost:5180"

# Default login provider: ApiBasic (API users) or WindowsCredentials (AD username + password via LDAP)
export FLOW_UI_AUTH_MODE="WindowsCredentials"

# Must match go-flowAPI's FLOW_WINDOWS_PROXY_SECRET
export FLOW_WINDOWS_PROXY_SECRET="<SHARED_PROXY_SECRET>"

# Active Directory LDAP settings for validating AD passwords & resolving AD groups on FreeBSD
export AD_DC_HOST="dc1.EXAMPLE.com"
export AD_DOMAIN="EXAMPLE"
export AD_REALM="EXAMPLE.COM"
export AD_LDAP_BASE_DN="DC=EXAMPLE,DC=com"

/opt/flow-ui/bin/flow-ui
```

Open `http://<freebsd-host>:5185` in your browser and sign in with either:
- **API Basic (`ApiBasic`)**: any user in `dbo.flow_api_users`, or
- **Windows / AD Credentials (`WindowsCredentials`)**: any Active Directory account (`EXAMPLE\username` or `username@EXAMPLE.com` + AD password) whose user or AD group is registered in `dbo.flow_api_users` / `dbo.flow_pipeline_acl`.

---

## 5. Option B: FreeBSD `rc.d` Background Service (`flow_ui`)

### Step 1: Configure `/usr/local/etc/flow-ui/flow-ui.env`

Edit `/usr/local/etc/flow-ui/flow-ui.env`:

```dotenv
# ==============================================================================
# ETL Madness FlowUI — FreeBSD Service Environment Configuration
# ==============================================================================
ASPNETCORE_ENVIRONMENT="Production"

# Bind address (use http://127.0.0.1:5185 if terminating TLS in nginx/Caddy/HAProxy)
ASPNETCORE_URLS="http://0.0.0.0:5185"

# Companion go-flowAPI running on the same FreeBSD host (port 5180)
FLOW_API_URL="http://localhost:5180"

# Default UI authentication mode:
#   ApiBasic           — Interactive API BasicAuth login (users can still switch to AD at login)
#   WindowsCredentials — Interactive Active Directory username + password (recommended for AD)
FLOW_UI_AUTH_MODE="WindowsCredentials"

# Shared secret matching /usr/local/etc/go-flow-api/go-flow-api.env
FLOW_WINDOWS_PROXY_SECRET="<SHARED_PROXY_SECRET>"

# Active Directory LDAP settings for validating AD passwords & group lookups on FreeBSD
AD_DC_HOST="dc1.EXAMPLE.com"
AD_DOMAIN="EXAMPLE"
AD_REALM="EXAMPLE.COM"
AD_LDAP_BASE_DN="DC=EXAMPLE,DC=com"
# AD_LDAP_PORT="389"   # Set to 636 for LDAPS

# Optional: Kestrel HTTPS certificate (if binding https:// in ASPNETCORE_URLS)
# ASPNETCORE_Kestrel__Certificates__Default__Path="/usr/local/etc/flow-ui/flow-ui.pfx"
# ASPNETCORE_Kestrel__Certificates__Default__Password="ChangeMe!"
```

> **Security Note (`Windows` vs `WindowsCredentials` on Multi-User FreeBSD Servers):**
> - Use **`WindowsCredentials`** (or `ApiBasic`) for shared FreeBSD hosts so every browser user must enter their own AD username and password.
> - To offer **both** Multi-user login (`ApiBasic` / `WindowsCredentials`) **and** passwordless `Windows Integrated Identity` SSO for a dedicated service account (e.g., `EXAMPLE\SVC_FLOW_UI`), set `FLOW_WINDOWS_USER="EXAMPLE\SVC_FLOW_UI"` in `/usr/local/etc/flow-ui/flow-ui.env` and register `EXAMPLE\SVC_FLOW_UI` in `dbo.flow_api_users`.

Lock down permissions on the environment file:
```sh
sudo chown root:flowui /usr/local/etc/flow-ui/flow-ui.env
sudo chmod 0640 /usr/local/etc/flow-ui/flow-ui.env
```

### Step 2: Enable and Start `flow_ui`

Ensure `/usr/local/bin` is on `PATH` for the `flow_ui` service so `/opt/flow-ui/bin/flow-ui` can locate `/usr/local/bin/dotnet`:

```sh
sudo sysrc flow_ui_enable="YES"
sudo sysrc flow_ui_env="PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"

# Optional rc.conf overrides (defaults shown):
# sudo sysrc flow_ui_user="flowui"
# sudo sysrc flow_ui_group="flowui"
# sudo sysrc flow_ui_env_file="/usr/local/etc/flow-ui/flow-ui.env"
# sudo sysrc flow_ui_chdir="/var/db/flow-ui"
# sudo sysrc flow_ui_logfile="/var/log/flow-ui/flow-ui.log"

sudo service flow_ui start
sudo service flow_ui status
```

### Step 3: Verify FlowUI & API Connectivity

```sh
# Check HTTP response from FlowUI
curl -I http://localhost:5185

# Check FlowUI service logs
tail -f /var/log/flow-ui/flow-ui.log

# Confirm go-flowAPI is also running and healthy
sudo service go_flow_api status
curl -s http://localhost:5180/api/v1/health
```

---

## 6. Optional: Passwordless Browser Windows SSO (`FLOW_UI_NEGOTIATE_SSO=true`)

To let domain-joined Windows browsers sign in passwordlessly as **each user's own AD account** (e.g. `EXAMPLE\U00001`, `EXAMPLE\FUSER1`) via HTTP Negotiate (Kerberos/SPNEGO) — instead of typing passwords or using a static `FLOW_WINDOWS_USER`:

1. **Register an HTTP Service Principal Name (SPN) in Active Directory** on your `SVC_FLOW_UI` service account and export its keytab:
   ```powershell
   # On a domain-joined Windows AD admin workstation:
   setspn -S HTTP/flowui.EXAMPLE.com EXAMPLE\SVC_FLOW_UI
   ktpass /out flow-ui.keytab /princ HTTP/flowui.EXAMPLE.com@EXAMPLE.COM /mapuser EXAMPLE\SVC_FLOW_UI /pass "YourServicePassword" /crypto AES256-SHA1 /ptype KRB5_NT_PRINCIPAL
   ```
2. **Install the keytab** (`0640`, readable by `flowui`) and enable `FLOW_UI_NEGOTIATE_SSO="true"` in `/usr/local/etc/flow-ui/flow-ui.env`:
   ```sh
   sudo install -o root -g flowui -m 0640 ./flow-ui.keytab /usr/local/etc/flow-ui/flow-ui.keytab
   ```
   ```dotenv
   FLOW_UI_NEGOTIATE_SSO="true"
   KRB5_CONFIG="/etc/krb5.conf"
   KRB5_KTNAME="/usr/local/etc/flow-ui/flow-ui.keytab"
   ```
3. **Access FlowUI via its FQDN** (`http://flowui.EXAMPLE.com:5185` or `https://flowui.EXAMPLE.com`, added to Windows *Local Intranet* sites in Edge/Chrome) and click **🪟 Browser Windows SSO** on the Login screen. FlowUI challenges the browser at `/auth/negotiate`, normalizes `user@EXAMPLE.COM` → `EXAMPLE\user`, and signs the user in with their own AD identity.

---

## 7. Troubleshooting Common FreeBSD Issues

1. **`dotnet: not found` in `/var/log/flow-ui/flow-ui.log` when starting `service flow_ui start`:**
   - FreeBSD `rc.d` runs with a minimal `PATH` that may exclude `/usr/local/bin`. Run:
     ```sh
     sudo sysrc flow_ui_env="PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"
     sudo service flow_ui restart
     ```

2. **`401 Unauthorized` or `Could not authenticate Windows identity with go-flowAPI`:**
   - Confirm `FLOW_WINDOWS_PROXY_SECRET` is **identical** in both `/usr/local/etc/go-flow-api/go-flow-api.env` and `/usr/local/etc/flow-ui/flow-ui.env`, and restart both services after editing.
   - Verify the AD user (e.g. `EXAMPLE\FUSER1`) or one of their AD security groups is registered and active (`is_active = 1`) in `dbo.flow_api_users` (or has rules in `dbo.flow_pipeline_acl`).

3. **`Active Directory LDAP connection error` when signing in with `WindowsCredentials`:**
   - Ensure `openldap26-client` and `cyrus-sasl-gssapi` are installed (`sudo pkg install openldap26-client cyrus-sasl-gssapi`).
   - Verify TCP connectivity to your Domain Controller:
     ```sh
     nc -zv dc1.EXAMPLE.com 389
     ```
   - Confirm `AD_DC_HOST`, `AD_DOMAIN`, `AD_REALM`, and `AD_LDAP_BASE_DN` are set in `/usr/local/etc/flow-ui/flow-ui.env`.

4. **`A Windows password is required to sign in as a different account`:**
   - Expected security check when `Windows Integrated Identity` is selected and a different username is entered without a password. Enter the password for that account or switch the login provider to `WindowsCredentials`.

5. **Antiforgery / Data Protection Key warnings on restart:**
   - `/usr/local/etc/rc.d/flow_ui` sets `HOME=/var/db/flow-ui` so ASP.NET Core persists Data Protection keys under `/var/db/flow-ui/.aspnet/DataProtection-Keys`. Ensure `/var/db/flow-ui` is owned by `flowui:flowui` (`0750`).
