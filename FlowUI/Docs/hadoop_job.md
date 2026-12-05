# Hadoop Job Execution Guide (`<hadoop_job>`)

The `<hadoop_job>` node submits, monitors, and manages batch workloads on Hadoop clusters via either **Apache Livy** (`engine="livy"`, default; alias `<livy>`) or the **YARN ResourceManager REST API** (`engine="yarn"`; alias `<yarn_job>`). It is implemented in pure Go (`CGO_ENABLED=0`) with built-in Basic and Kerberos/SPNEGO authentication, polling, retries, and automatic remote job cancellation.

---

## Supported Engines

| Engine | XML Tag / Alias | Target REST API | Best For |
| :--- | :--- | :--- | :--- |
| **`livy`** *(default)* | `<hadoop_job engine="livy">` or `<livy>` | Apache Livy (`/batches`) | Submitting **Apache Spark** `.jar` (Scala/Java) or `.py` (PySpark) batch jobs with clean structured attributes (`file`, `class_name`, `args`, `conf`). |
| **`yarn`** | `<hadoop_job engine="yarn">` or `<yarn_job>` | YARN ResourceManager (`/ws/v1/cluster/apps`) | Submitting MapReduce, custom ApplicationMasters, or arbitrary YARN container specs directly to the ResourceManager (see [`docs/yarn_job.md`](yarn_job.md)). |

---

## Lifecycle & Cancellation Behavior

1. **Submission**:
   - **`livy`**: `POST <url>/batches` using either structured XML attributes or an inline JSON body (interpolated with `{{VarName}}`). Stores the returned batch `id` in `job_id_var`.
   - **`yarn`**: Allocates an `application-id` via `POST <url>/ws/v1/cluster/apps/new-application` (if omitted), then submits `POST <url>/ws/v1/cluster/apps`. Stores the `application-id` in `job_id_var`.
2. **Polling** (`wait="true"`, default):
   - **`livy`**: Polls `GET <url>/batches/{id}/state` every `poll_interval` (default `3s`). Succeeds on `success`; fails on `dead`, `killed`, or `error` and automatically fetches the batch logs (`GET /batches/{id}/log?from=0&size=200`) into the node result.
   - **`yarn`**: Polls `GET <url>/ws/v1/cluster/apps/{appId}` every `poll_interval`. Succeeds when `state="FINISHED"` and `finalStatus="SUCCEEDED"`; fails on any other terminal state with YARN diagnostics.
3. **Automatic Cleanup on Timeout or Cancellation**:
   - When `timeout` expires or `Executor.CancelRun(runID)` is invoked, `flow` automatically terminates the remote job:
     - **`livy`**: `DELETE <url>/batches/{id}`
     - **`yarn`**: `PUT <url>/ws/v1/cluster/apps/{appId}/state` with `{"state":"KILLED"}`

---

## Attribute Reference

| Attribute | Alias(es) | Required | Default | Description |
| :--- | :--- | :---: | :---: | :--- |
| `id` | — | No | Auto-generated | Unique step identifier. |
| `engine` | `mode` | No | `livy` | Execution engine: `livy` or `yarn`. |
| `url` | `uri`, `endpoint` | **Yes** | — | Base Livy server URL (e.g., `https://livy.corp:8998`) or YARN RM URL (`http://rm.corp:8088`). Supports `{{VarName}}`. |
| `file` | — | Livy *(unless inline JSON)* | — | Path to the Spark `.jar` or `.py` file (e.g., `hdfs:///apps/spark/etl.jar`). |
| `class_name` | `classname` | No | — | *(Livy)* Main class name for Scala/Java `.jar` jobs (e.g., `com.acme.DailyETL`). |
| `args` | — | No | — | *(Livy)* Command-line arguments as a JSON array (`["2026-12-03","prod"]`) or comma-separated list (`2026-12-03,prod`). |
| `conf` | — | No | — | *(Livy)* JSON object of Spark configuration properties (e.g., `{"spark.executor.memory":"4g"}`). |
| `queue` | — | No | — | YARN scheduler queue name. |
| `job_name` | `name` | No | — | Batch or YARN application display name. |
| `wait` | — | No | `true` | Wait for job completion (`true`) or return immediately after submission (`false`). |
| `poll_interval` | — | No | `3s` | Polling frequency while `wait="true"`. |
| `timeout` | — | No | `30m` | Overall deadline before canceling/killing the remote job. |
| `job_id_var` | `app_id_var` | No | — | Variable receiving the Livy batch ID or YARN `application-id`. |
| `output_variable` | `output_variable` | No | — | Variable receiving the final status JSON response. |
| `auth` | — | No | `none` | Authentication mode: `none`, `basic`, or `kerberos` / `spnego`. |
| `user` / `password` | `username` / `pass` | No | — | Credentials for `basic` auth (or Kerberos password login). |
| `spn` | — | No | — | SPNEGO Service Principal Name (e.g., `HTTP/livy.corp.local`). |
| `keytab` / `ccache` | — | No | `KRB5_KTNAME` / `KRB5CCNAME` | Kerberos keytab or credential cache path (`FILE:` prefix stripped automatically). |
| `principal` / `realm` / `krb5_conf` | — | No | Env / `/etc/krb5.conf` | Kerberos principal, realm, and `krb5.conf` path. |
| `tls_insecure_skip_verify` | — | No | `false` | Skip TLS certificate verification for self-signed endpoints. |
| `retries` / `retry_*` | — | No | `0` | Node-level retry policy (`retries`, `retry_delay`, `retry_backoff`, `retry_max_delay`, `retry_on`). |

---

## Examples

### Example 1: Spark Scala/Java `.jar` Job via Apache Livy

Submits a compiled Spark JAR on HDFS using structured XML attributes, waits for completion, and stores the batch ID and final status.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="LIVY_URL" type="string" value="http://livy.internal:8998" />
        <variable name="RUN_DATE" type="string" value="2026-12-03" />
    </variables>

    <flow>
        <hadoop_job id="spark_daily_orders"
                    engine="livy"
                    url="{{LIVY_URL}}"
                    file="hdfs:///apps/spark/orders-etl-assembly.jar"
                    class_name="com.acme.etl.DailyOrdersJob"
                    args="{{RUN_DATE}},production"
                    queue="etl_batch"
                    job_name="daily_orders_{{RUN_DATE}}"
                    conf='{"spark.executor.memory":"4g","spark.executor.cores":2,"spark.sql.shuffle.partitions":"200"}'
                    wait="true"
                    poll_interval="5s"
                    timeout="45m"
                    retries="2"
                    retry_delay="10s"
                    job_id_var="LIVY_BATCH_ID"
                    output_variable="LIVY_RESULT" />
    </flow>
</pipeline>
```

---

### Example 2: PySpark Job with Kerberos / SPNEGO Authentication

Submits a PySpark script over HTTPS with SPNEGO/Kerberos keytab authentication and JSON-array `args` (useful when arguments themselves contain commas or spaces).

```xml
<livy id="pyspark_customer_features"
      url="https://livy.corp.local:8998"
      auth="spnego"
      spn="HTTP/livy.corp.local"
      keytab="/etc/security/keytabs/etl_svc.keytab"
      principal="etl_svc"
      realm="CORP.LOCAL"
      krb5_conf="/etc/krb5.conf"
      file="hdfs:///apps/pyspark/build_features.py"
      args='["--date","2026-12-03","--regions","us-east,eu-west"]'
      queue="ml_features"
      job_name="customer_features_20261203"
      poll_interval="5s"
      timeout="1h"
      job_id_var="PYSPARK_BATCH_ID"
      output_variable="PYSPARK_RESULT" />
```

---

### Example 3: Advanced Livy Batch with Raw Inline JSON Payload

When you need full Livy `/batches` fields (such as `jars`, `pyFiles`, `archives`, `driverMemory`, `driverCores`, `numExecutors`, or `proxyUser`), supply an inline JSON body. When an inline body is present, it takes precedence over the structured `file`/`class_name`/`args`/`conf` attributes while still supporting `{{VarName}}` interpolation.

```xml
<hadoop_job id="spark_custom_payload"
            engine="livy"
            url="https://livy.corp.local:8998"
            auth="basic"
            user="{{LIVY_USER}}"
            password="{{LIVY_PASS}}"
            poll_interval="5s"
            timeout="1h"
            job_id_var="BATCH_ID"
            output_variable="BATCH_STATE_JSON">
    <![CDATA[
    {
      "file": "hdfs:///apps/pyspark/enrich_sales.py",
      "pyFiles": ["hdfs:///apps/pyspark/libs/common_utils.zip"],
      "jars": ["hdfs:///apps/spark/jars/mssql-jdbc.jar"],
      "args": ["--run-date", "{{RUN_DATE}}"],
      "proxyUser": "etl_svc",
      "queue": "production",
      "name": "enrich_sales_{{RUN_DATE}}",
      "driverMemory": "2g",
      "driverCores": 1,
      "executorMemory": "4g",
      "executorCores": 2,
      "numExecutors": 6,
      "conf": {
        "spark.dynamicAllocation.enabled": "true",
        "spark.sql.parquet.compression.codec": "snappy"
      }
    }
    ]]>
</hadoop_job>
```

---

### Example 4: Direct YARN ResourceManager Job (`engine="yarn"`)

Submits a YARN application directly to the ResourceManager REST API (see [`docs/yarn_job.md`](yarn_job.md) for additional YARN-specific patterns).

```xml
<hadoop_job id="yarn_compaction"
            engine="yarn"
            url="http://rm.internal:8088"
            queue="etl_batch"
            job_name="nightly_compaction"
            poll_interval="5s"
            timeout="30m"
            job_id_var="YARN_APP_ID"
            output_variable="YARN_STATUS">
    <![CDATA[
    {
      "application-type": "MAPREDUCE",
      "resource": { "memory": 2048, "vCores": 2 },
      "am-container-spec": {
        "commands": {
          "command": "hadoop jar /opt/jobs/compact.jar /warehouse/raw /warehouse/compacted"
        }
      }
    }
    ]]>
</hadoop_job>
```

---

### Example 5: End-to-End Warehouse ETL (SQL → HDFS-Staged Hive → Spark via `<hadoop_job>` → Trino Verification)

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="RUN_DATE" type="string" value="2026-12-03" />
    </variables>

    <databases>
        <database name="oltp_pg" driver="postgres" connection_string="postgres://reader:{{PG_PASSWORD}}@pg.internal:5432/orders?sslmode=require" />
        <database name="hdfs_stage" driver="webhdfs" connection_string="http://namenode.internal:9870/webhdfs/v1?user=etl" />
        <database name="hive_dw" driver="hive" workload="hadoop" connection_string="hive://etl:{{HIVE_PASSWORD}}@hiveserver.internal:10000/raw?auth=LDAP" />
        <database name="trino_dw" driver="trino" workload="hadoop" connection_string="http://etl@trino.internal:8080?catalog=hive&amp;schema=marts" />
    </databases>

    <flow>
        <!-- 1. Stream OLTP rows into Hive via HDFS staging + LOAD DATA INPATH -->
        <sql_bulk id="ingest_raw_orders"
                  db="oltp_pg"
                  target_db="hive_dw"
                  target_table="raw.orders_daily"
                  stage_store="hdfs_stage"
                  stage_prefix="/user/etl/flow_stage"
                  stage_format="tsv"
                  output_variable="INGESTED_ROWS">
            SELECT order_id, customer_id, amount, order_date
            FROM public.orders
            WHERE order_date = '{{RUN_DATE}}'
        </sql_bulk>

        <!-- 2. Run Spark aggregation job via Apache Livy to build mart table -->
        <hadoop_job id="build_customer_mart"
                    engine="livy"
                    url="http://livy.internal:8998"
                    file="hdfs:///apps/spark/customer-mart.jar"
                    class_name="com.acme.marts.BuildCustomerMart"
                    args="{{RUN_DATE}}"
                    queue="etl_batch"
                    poll_interval="5s"
                    timeout="45m"
                    job_id_var="SPARK_BATCH_ID" />

        <!-- 3. Verify curated row count via Trino -->
        <sql id="verify_mart" db="trino_dw" output_variable="MART_COUNT">
            SELECT COUNT(*) FROM marts.customer_daily_summary WHERE summary_date = DATE '{{RUN_DATE}}'
        </sql>
    </flow>
</pipeline>
```
