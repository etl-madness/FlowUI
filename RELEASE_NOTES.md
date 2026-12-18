# Release Notes — `FlowUI` (Flow Builder Studio)

## Release Notes (`v1.6.0`) — Zero-Trust AD SSO (`aud=FlowAPI`), Multi-Key (`kid`) Rotation & mTLS Hardening

### Overview

Version `v1.6.0` pairs with **`FlowAPI v1.6.0`** (`github.com/etl-madness/flowcore v1.6.1`), completing the zero-trust Active Directory authentication architecture and aligning SSO assertion tokens and packaging with `FlowAPI`:

1. **SSO Assertion Audience (`aud="FlowAPI"`) & Multi-Key (`kid`) Rotation (`FlowUI/Services/Auth/WindowsIntegratedUiAuthProvider.cs`, `FlowUI/Config/AppConfig.cs`)**:
   - Updated `SignSsoAssertionJwt` to emit `aud = "FlowAPI"` (strictly matching `FlowAPI v1.6.0`'s `SSOAssertionAudience`).
   - Added optional `FLOW_UI_SSO_KEY_ID` (`AppConfig.ResolveSsoKeyId()`) so `FlowUI` emits a JWS `kid` protected header when signing 30-second single-use `ES256`/`ES384` Browser Negotiate SSO assertions, enabling zero-downtime key rotation and per-`FlowUI`-node signing keys against `FlowAPI`'s `FLOW_UI_SSO_PUBLIC_KEYS`.
2. **Documentation, Packaging & Tests (`AUTHENTICATION_ARCHITECTURE.md`, `ENVIRONMENT_VARIABLES.md`, `packaging/*`, `FlowUI.Tests/*`)**:
   - Synced `AUTHENTICATION_ARCHITECTURE.md` (including the new Threat-Model Settings Checklists) and updated `ENVIRONMENT_VARIABLES.md`, `.env.example`, `packaging/etc/flow-ui/flow-ui.env`, `packaging/man/man5/flow-ui.env.5`, and `packaging/services/windows/Install-FlowUIService.ps1` with `FLOW_UI_SSO_KEY_ID`, `FLOW_UI_SSO_PRIVATE_KEY_FILE`, and `FlowAPI v1.6.0` security hardening variables.
   - Added unit tests in `FlowUI.Tests/AuthServicesTests.cs` verifying `aud == "FlowAPI"` and `kid` JWS header emission, and sanitized unit tests and documentation to remove environment-specific hostnames and paths.

---

## Release Notes (`v1.5.5`) — XSD `http`/`https` `XMLSchema-instance` Compatibility & `go-flowAPI v1.5.4` Alignment

### Overview

Version `v1.5.5` pairs with **`go-flowAPI v1.5.4`** and **`github.com/etl-madness/flow v1.5.4`**, updating bundled XML schemas (`FlowUI/xsd/pipeline.xsd` and `FlowUI/xsd/options.xsd`) for `http://` and `https://` `XMLSchema-instance` compatibility:

1. **XSD `http://` & `https://` `XMLSchema-instance` Validation (`FlowUI/xsd/pipeline.xsd`, `FlowUI/xsd/options.xsd`, `FlowUI.Tests/V150SchemaTests.cs`)**:
   - Added `<xs:anyAttribute namespace="https://www.w3.org/2001/XMLSchema-instance" processContents="skip" />` to `<pipeline>` in `pipeline.xsd` and `<flow_cli_options>` in `options.xsd` so Pipeline and CLI Options XML files validate cleanly with either `http://` or `https://` for both `xmlns:xsi` and `xsi:noNamespaceSchemaLocation` while continuing to reject unknown attributes.
2. **Version & API Compatibility Metadata (`FlowUI/product_version.json`, `FlowUI/FlowUI.csproj`, `FlowUI/Docs/flowui_and_goflowapi.md`)**:
   - Updated `FlowUI` to `v1.5.5` targeting **`go-flowAPI v1.5.4`** (`flow v1.5.4`).

---

## Release Notes (`v1.5.4`) — Kafka Read-Without-Commit & Idle Timeout Options (`go-flowAPI v1.5.3` / `flow v1.5.3`)

### Overview

Version `v1.5.4` pairs with **`go-flowAPI v1.5.3`** and **`github.com/etl-madness/flow v1.5.3`**, adding Visual Designer authoring, schema validation, and Handbook documentation for `<kafka>` non-committing reads (`commit_offsets="false"`) and clean empty-poll timeouts (`idle_timeout`):

1. **Kafka Component Help, XML Ordering & Schema Parity (`FlowUI/Services/CatalogService.cs`, `FlowUI/Services/XmlGeneratorService.cs`, `FlowUI/xsd/pipeline.xsd`)**:
   - Added `commit_offsets` (`Default`/`true`/`false`, omitted when unset so write nodes remain valid) and `idle_timeout` (`<= timeout` clean empty-poll duration) to the `<kafka>` component catalog and `KafkaType` in `FlowUI/xsd/pipeline.xsd`.
   - Aligned all 24 `<kafka>` field descriptions and help tooltips with `flow`'s `docs/kafka.md` (including optional `group` rules when `commit_offsets="false"`), and updated canonical `<kafka>` XML attribute ordering in `XmlGeneratorService.cs`.

2. **Handbook & Contextual Guide Alignment (`FlowUI/Docs/kafka.md`, `FlowUI/Services/DocsService.cs`)**:
   - Synced `FlowUI/Docs/kafka.md` with `flow/docs/kafka.md`, covering the full attribute reference table, non-committing group peeks vs. groupless direct partition reads, immediate consumer cleanup inside SQL transactions, `idle_timeout` broker/group readiness semantics, and XSD-validated `<pipeline>` examples.
   - Added contextual related-guide shortcuts (`<group>`, `<json_path>`, `<database>`) when opening the `<kafka>` documentation modal.

3. **Version & API Compatibility Metadata (`FlowUI/product_version.json`, `FlowUI/FlowUI.csproj`, `FlowUI.Tests/`)**:
   - Updated `FlowUI` to `v1.5.4` targeting **`go-flowAPI v1.5.3`** (`flow v1.5.3`), and added schema, catalog, importer/generator round-trip, and Handbook XSD validation tests.

---

## Release Notes (`v1.5.0`) — `flow v1.5.0` Schema Upgrade, Standardized Variable Attributes, Distributed `<lock>` & Hadoop Ecosystem Suite

### Overview

Version `v1.5.0` pairs with **`go-flowAPI v1.5.0`** and **`github.com/etl-madness/flow v1.5.0`**, upgrading all component definitions and generated XML to the canonical `input_variable` / `output_variable` schema (`pipeline.xsd`) and adding full **Hadoop & Big Data** and **Distributed `<lock>`** authoring and documentation:

1. **`flow v1.5.0` Component Catalog & Schema Parity (`Services/CatalogService.cs`, `Services/XmlGeneratorService.cs`, `Services/StudioStateService.cs`, `xsd/pipeline.xsd`)**:
   - Standardized all 31 catalog components across 10 categories to canonical `input_variable` and `output_variable` attributes (plus `uri` / `status_code_var` on `<http_client>`, `path` / `xpath` on extraction nodes, `append` on `<file_save>`, `operator` on `<assert>`, and `<xml_xpath>` canonical tag emission).
   - Added `RetryPolicyFields` (`retries`, `retry_delay`, `retry_backoff`, `retry_max_delay`, `retry_on`) across database, KV, script, HTTP, and Hadoop components.
   - Updated `StudioStateService.PopulateDefaultSetupNodes` and `SeedDefaultDraft` so new Pipeline and Config drafts validate cleanly out-of-the-box against `pipeline.xsd`.

2. **Hadoop & Big Data Palette Category, Drivers & Guides (`Services/CatalogService.cs`, `Services/DocsService.cs`, `Components/Tabs/SettingsTab.razor`, `Docs/`)**:
   - Added the **Hadoop & Big Data** category with **`<hdfs>`** (HDFS / WebHDFS / Knox file ops), **`<hadoop_job>`** (unified Livy / YARN job runner), **`<livy>`** (Apache Livy Spark batches), and **`<yarn_job>`** (YARN ResourceManager applications), plus HDFS staging fields (`stage_store`, `stage_prefix`, `stage_format`) on `<sql_bulk>`.
   - Added `hdfs`, `webhdfs`, `swebhdfs`, `httpfs`, `hive`, `hive2`, `impala`, `sparksql`, and `trino` drivers to `<database>` and the Settings DB Connection Tester.
   - Bundled and wired `hadoop.md` (**Hadoop Ecosystem Guide**), `hadoop_job.md`, `yarn_job.md`, `lock.md`, and `lua.md`, and synced all 29 shared component guides to `v1.5.0` across `DocGuideModal` and `/handbook`.

3. **Distributed `<lock>` Container & Designer Enhancements (`Components/Shared/NodeCard.razor`, `Components/Shared/NodeEditModal.razor`, `Services/XmlImporterService.cs`, `docker/init/sqlserver-init.sql`)**:
   - Added **`<lock>`** under Control Flow with nested child container rendering in `NodeCard.razor` and container parsing in `XmlImporterService.cs`.
   - Enabled `-- Select DB --` quick-pickers on `db`, `target_db`, and `stage_store` fields in `NodeEditModal.razor`, and added `dbo.flow_locks` / `dbo.flow_template_content` to `docker/init/sqlserver-init.sql`.

### Packaging fixes
- Windows PowerShell package builds now resolve versions from `-Version`, `VERSION`, or the latest reachable Git tag, preserve a leading `v` in artifact filenames, and reject MSI versions outside Windows Installer limits.

---

## Release Notes (`v1.4.2`) — Windows / AD Template Role Mapping Fix & Version Parity

### Overview

Version `1.4.2` pairs with **`go-flowAPI v1.4.2`** to fix `template-viewer` and `template-admin` role resolution for Windows/AD-authenticated users and aligns Studio version labels:

1. **Template Permission Parsing in `FlowApiClient.MapApiPermissionToUser` (`FlowUI/Services/FlowApiClient.cs`)**:
   - Directly maps `template-viewer` (`template_viewer`, `templates-read-all`, `template-reader`) and `template-admin` (`template_admin`, `templates-all`) tokens—including whitespace-padded or comma-combined strings such as `write,template-viewer`—to `AppUser.CanWriteTemplates`, `AppUser.CanViewAllTemplates`, and `AppUser.CanManageAllTemplates`.
   - Ensures the Templates tab (`TemplatesTab.razor`) immediately reflects cross-author template visibility rather than falling back to `"Showing your templates only"`.

2. **Studio Version Parity (`FlowUI.csproj`, `Components/Pages/Home.razor`, `Components/Shared/LoginPanel.razor`)**:
   - Aligned assembly/package version and UI version badges (`Studio v1.4.2`) across the Login screen and Studio header bar.

3. **Unit Tests (`FlowUI.Tests/FlowApiClientTests.cs`)**:
   - Added `MapApiPermissionToUser_MapsTemplatePermissionsCorrectly` covering `\twrite,template-viewer`, `read-only,template-viewer`, `scoped,template-admin`, `all`, and `write` (**123/123** passing).

---

## Release Notes (`v1.4.1`) — Pipeline, Options & Config Templates Workspace & Designer Workflows

### Overview

Version `1.4.1` pairs with **`go-flowAPI v1.4.1`** to add end-to-end support for saving, browsing, editing, and instantiating reusable **Pipeline, Options, and Config Templates** with authorship metadata and per-user isolation:

1. **Dedicated Templates Tab (`Components/Tabs/TemplatesTab.razor`, `Components/Pages/Home.razor`)**:
   - Browse and search templates filtered by type (`All`, `Pipeline`, `Config`, `Options`), displaying **Author (`CreatedBy`)**, **Created (UTC)**, and **Updated (UTC)** (with `UpdatedBy`).
   - Create new Pipeline, Config, or Options template drafts directly from the Templates toolbar.
   - Row actions to **Edit / View in Designer**, **Save as Live Pipeline / Config / Options**, or **Delete** (enforcing ownership and `template-viewer` / `template-admin` / `all` permissions).

2. **Visual Designer Template Workflows (`Components/Tabs/PipelineDesignerTab.razor`, `Components/Shared/TemplateActionModal.razor`)**:
   - **Save as Template**: Save any live Pipeline, Config, or Options draft directly as a reusable template via the toolbar button and modal.
   - **Edit Templates in Designer**: Clear **Template Mode** banner showing author and last-updated timestamp, **Run** disabled (templates are non-runnable), **Save Template** to update in place, and **Save as Pipeline / Config / Options...** to promote into a live artifact (with optional pipeline group assignment).

3. **Settings Role Selector (`Components/Tabs/SettingsTab.razor`)**:
   - Added `template-viewer` and `template-admin` role combinations (`write,template-viewer`, `read-only,template-viewer`, `write,template-admin`, `template-admin`) to the API User permission selector.

---

## Release Notes (`v1.3.3`) — Logs Database Server Telemetry, `sql_bulk` Source > Target Display & Kerberos Docs

### Overview

Version `1.3.3` pairs with **`go-flowAPI v1.3.10`** to surface database server telemetry directly in the Logs workspace and expands embedded SQL Server Kerberos connection string documentation:

1. **Logs Tab — Database Server & `sql_bulk` Transfer Visibility (`Components/Tabs/LogsTab.razor`, `Components/Shared/EventDetailModal.razor`, `Models/TelemetryModels.cs`)**:
   - **Pipeline Runs**: Added a **Log DB Server** column showing the database server/catalog receiving run logs (`db_server`).
   - **Step Execution Events**: Added a **DB Server** column displaying the database server associated with each step's SPID.
   - **Cross-Database `sql_bulk` Formatting**: Automatically renders `source->target` telemetry pairs as `source > target` for database server, DB user, and SPID in both the Step Execution Events table and the Pipeline Step Event Detail modal.

2. **Embedded Connection String Documentation (`FlowUI/Docs/database_connection_strings.md`)**:
   - Added `authenticator`, `krb5-credcachefile`, `krb5-keytabfile`, `krb5-configfile`, `krb5-realm`, and `ServerSPN` to the SQL Server options reference.
   - Added Linux/FreeBSD/OpenBSD/macOS Active Directory Kerberos (`authenticator=krb5`) examples and the Unix authentication mode selection note (`SQL Auth` vs `NTLM` vs `Kerberos`).

3. **Unit Tests (`FlowUI.Tests/ModelsTests.cs`)**:
   - Added tests covering `DbServer` / `DatabaseServer` deserialization, `EffectiveDbServer`, and `sql_bulk` `source > target` formatting for server, user, and SPID (**110/110** passing).
