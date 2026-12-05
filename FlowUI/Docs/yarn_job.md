# YARN Job Execution Guide (`<yarn_job>`)

The `<yarn_job>` node (an alias for `<hadoop_job engine="yarn">`) submits, monitors, and manages applications directly through the **Apache Hadoop YARN ResourceManager REST API** in pure Go (`CGO_ENABLED=0`).

---

## How `<yarn_job>` Works

When executed, `<yarn_job>` performs the standard YARN REST submission lifecycle:

1. **Allocate Application ID** (automatic if `"application-id"` is omitted from the JSON payload):
   - Sends `POST <url>/ws/v1/cluster/apps/new-application` and injects the returned `application-id` into the submission JSON.
   - Also injects `queue` and `application-name` from XML attributes if not already present in the JSON body.
2. **Submit Application**:
   - Sends `POST <url>/ws/v1/cluster/apps` with the interpolated JSON payload.
   - Stores the allocated `application-id` into `job_id_var` (or `app_id_var`) if configured.
3. **Poll Until Completion** (when `wait="true"`, the default):
   - Polls `GET <url>/ws/v1/cluster/apps/{application-id}` every `poll_interval` (default `3s`) until the application reaches a terminal state:
     - `state="FINISHED"` and `finalStatus="SUCCEEDED"` → node succeeds and stores the final YARN JSON response in `output_variable`.
     - `state="FINISHED"` with any other `finalStatus` (e.g., `FAILED`, `KILLED`), or `state="FAILED"` / `state="KILLED"` → node fails and surfaces YARN's `diagnostics`.
4. **Automatic Remote Kill on Cancellation / Timeout**:
   - If the node hits `timeout`, the pipeline context cancels, or `Executor.CancelRun(runID)` is called while polling, `flow` automatically sends `PUT <url>/ws/v1/cluster/apps/{application-id}/state` with `{"state":"KILLED"}` so orphaned YARN containers do not keep running.

---

## Attribute Reference

| Attribute | Alias(es) | Required | Default | Description |
| :--- | :--- | :---: | :---: | :--- |
| `id` | — | No | Auto-generated | Unique step identifier. |
| `url` | `uri`, `endpoint` | **Yes** | — | Base YARN ResourceManager URL (e.g., `http://rm.corp:8088` or `https://rm.corp:8090`). Supports `{{VarName}}`. |
| `queue` | — | No | — | YARN scheduler queue name (injected as `"queue"` if omitted from JSON payload). |
| `job_name` | `name` | No | — | Application display name (injected as `"application-name"` if omitted from JSON payload). |
| `wait` | — | No | `true` | If `true`, polls until terminal YARN state; if `false`, returns immediately after submission. |
| `poll_interval` | — | No | `3s` | Polling interval while waiting for completion (Go duration string, e.g., `2s`, `10s`). |
| `timeout` | — | No | `30m` | Overall deadline for submission and polling before killing the YARN application. |
| `job_id_var` | `app_id_var` | No | — | Pipeline variable that receives the YARN `application-id` (e.g., `application_1700000000000_0042`). |
| `output_variable` | `output_variable` | No | — | Pipeline variable that receives the final YARN status JSON response. |
| `auth` | — | No | `none` | Authentication mode: `none`, `basic`, or `kerberos` / `spnego`. |
| `user` | `username` | No | — | Username for `basic` auth. |
| `password` | `pass` | No | — | Password for `basic` auth (or Kerberos password login). |
| `spn` | — | No | — | Service Principal Name for SPNEGO/Kerberos (e.g., `HTTP/rm.corp.local`). |
| `keytab` | — | No | `KRB5_KTNAME` | Path to Kerberos keytab file (strips `FILE:` prefix automatically). |
| `ccache` | — | No | `KRB5CCNAME` | Path to Kerberos credential cache file (strips `FILE:` prefix automatically). |
| `principal` | — | No | Env fallback | Kerberos principal name (e.g., `etl_svc` or `etl_svc@CORP.LOCAL`). |
| `realm` | — | No | `krb5.conf` | Kerberos realm (e.g., `CORP.LOCAL`). |
| `krb5_conf` | — | No | `/etc/krb5.conf` | Path to `krb5.conf` (falls back to `KRB5_CONFIG`). |
| `tls_insecure_skip_verify` | — | No | `false` | Skips TLS certificate verification for self-signed ResourceManager endpoints. |
| `retries` | — | No | `0` | Retry attempts on transient `http` errors. Also supports `retry_delay`, `retry_backoff`, `retry_max_delay`, `retry_on`. |

> [!NOTE]
> The inline body of `<yarn_job>` must be a valid YARN application submission JSON object (wrap in `<![CDATA[ ... ]]>` to avoid XML escaping issues). `{{VarName}}` placeholders inside the JSON body are interpolated automatically before submission.

---

## Examples

### Example 1: Basic YARN Application Submission with Status Inspection

Submits a YARN application, waits for completion, captures the `application-id`, and extracts the tracking URL from the YARN response JSON using `<json_path>`.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="YARN_RM_URL" type="string" value="http://rm.internal:8088" />
        <variable name="RUN_DATE" type="string" value="2026-12-03" />
    </variables>

    <flow>
        <yarn_job id="nightly_compaction"
                  url="{{YARN_RM_URL}}"
                  queue="etl_batch"
                  job_name="compaction_{{RUN_DATE}}"
                  wait="true"
                  poll_interval="5s"
                  timeout="45m"
                  job_id_var="YARN_APP_ID"
                  output_variable="YARN_STATUS_JSON">
            <![CDATA[
            {
              "application-type": "YARN",
              "unmanaged-AM": false,
              "max-app-attempts": 2,
              "resource": {
                "memory": 2048,
                "vCores": 2
              },
              "am-container-spec": {
                "commands": {
                  "command": "hadoop jar /opt/etl/compactor.jar --date {{RUN_DATE}} --input /data/raw/{{RUN_DATE}} --output /data/curated/{{RUN_DATE}}"
                },
                "environment": {
                  "entry": [
                    { "key": "HADOOP_USER_NAME", "value": "etl" }
                  ]
                }
              }
            }
            ]]>
        </yarn_job>

        <json_path id="extract_tracking_url"
                   input_variable="YARN_STATUS_JSON"
                   path="$.app.trackingUrl"
                   output_variable="TRACKING_URL" />

        <script id="log_result" language="go">
            package main
            import (
                "fmt"
                "host/vars"
            )
            func main() {
                fmt.Printf("YARN job %s succeeded. Tracking URL: %s\n",
                    vars.GetString("YARN_APP_ID"),
                    vars.GetString("TRACKING_URL"))
            }
        </script>
    </flow>
</pipeline>
```

---

### Example 2: Kerberos / SPNEGO-Authenticated YARN Job over HTTPS

Authenticates to a Kerberized ResourceManager using a keytab and SPNEGO. You can omit `keytab`/`principal`/`realm` if `KRB5CCNAME` (via `kinit`) or `KRB5_KTNAME` is already configured in the environment.

```xml
<yarn_job id="secure_yarn_job"
          url="https://rm.corp.local:8090"
          auth="spnego"
          spn="HTTP/rm.corp.local"
          keytab="/etc/security/keytabs/etl_svc.keytab"
          principal="etl_svc"
          realm="CORP.LOCAL"
          krb5_conf="/etc/krb5.conf"
          queue="production"
          job_name="secure_ledger_rollup"
          retries="2"
          retry_delay="5s"
          retry_backoff="exponential"
          poll_interval="5s"
          timeout="1h"
          job_id_var="SECURE_APP_ID"
          output_variable="SECURE_APP_STATUS">
    <![CDATA[
    {
      "application-type": "MAPREDUCE",
      "resource": { "memory": 4096, "vCores": 2 },
      "am-container-spec": {
        "commands": {
          "command": "hadoop jar /opt/jobs/ledger-rollup.jar /warehouse/ledger/in /warehouse/ledger/out"
        }
      }
    }
    ]]>
</yarn_job>
```

---

### Example 3: Fire-and-Forget Submission (`wait="false"`)

Submits a long-running YARN application without blocking the pipeline, returning the allocated `application-id` immediately so downstream steps can log or register it.

```xml
<yarn_job id="launch_async_backfill"
          url="http://rm.internal:8088"
          queue="backfill"
          job_name="historical_backfill_2025"
          wait="false"
          job_id_var="BACKFILL_APP_ID"
          output_variable="SUBMIT_RESPONSE">
    <![CDATA[
    {
      "application-type": "YARN",
      "resource": { "memory": 4096, "vCores": 4 },
      "am-container-spec": {
        "commands": {
          "command": "hadoop jar /opt/jobs/backfill.jar --year 2025"
        }
      }
    }
    ]]>
</yarn_job>
```

---

### Example 4: End-to-End HDFS Upload → YARN Processing → HDFS Download

Combines `<hdfs>` and `<yarn_job>` in a single pipeline: uploads a local batch file to HDFS, runs a YARN job to process it, and downloads the resulting report back into the job workspace.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="BATCH_ID" type="string" value="20261203" />
    </variables>

    <databases>
        <database name="lake"
                  driver="webhdfs"
                  connection_string="http://namenode.internal:9870/webhdfs/v1?user=etl" />
    </databases>

    <flow>
        <!-- 1. Stage local input file to HDFS -->
        <hdfs id="upload_input"
              db="lake"
              op="put"
              local_path="incoming/events_{{BATCH_ID}}.csv"
              remote_path="/etl/in/{{BATCH_ID}}/events.csv"
              overwrite="true" />

        <!-- 2. Run YARN job to transform HDFS data -->
        <yarn_job id="transform_events"
                  url="http://rm.internal:8088"
                  queue="etl"
                  job_name="events_transform_{{BATCH_ID}}"
                  poll_interval="3s"
                  timeout="30m"
                  job_id_var="TRANSFORM_APP_ID">
            <![CDATA[
            {
              "application-type": "MAPREDUCE",
              "resource": { "memory": 2048, "vCores": 2 },
              "am-container-spec": {
                "commands": {
                  "command": "hadoop jar /opt/etl/events-mr.jar /etl/in/{{BATCH_ID}} /etl/out/{{BATCH_ID}}"
                }
              }
            }
            ]]>
        </yarn_job>

        <!-- 3. Download processed summary back to local workspace -->
        <hdfs id="download_summary"
              db="lake"
              op="get"
              remote_path="/etl/out/{{BATCH_ID}}/part-r-00000"
              local_path="output/summary_{{BATCH_ID}}.tsv" />
    </flow>
</pipeline>
```

---

## `<yarn_job>` vs. `<livy>`

- Use **`<yarn_job>`** (`<hadoop_job engine="yarn">`) when submitting arbitrary YARN / MapReduce / custom AM applications directly to the YARN ResourceManager REST API (`/ws/v1/cluster/apps`).
- Use **`<livy>`** (`<hadoop_job engine="livy">`) when submitting **Apache Spark** `.jar` or `.py` batch jobs through Apache Livy (`/batches`), which avoids manually authoring `am-container-spec` JSON (see [`docs/hadoop.md`](hadoop.md)).
