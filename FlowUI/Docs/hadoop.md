# Hadoop Ecosystem Guide (HDFS, WebHDFS, Hive, Impala, SparkSQL, Trino, YARN & Livy)

`flow` provides pure-Go (`CGO_ENABLED=0`) integration across the Hadoop ecosystem:
1. **HDFS & WebHDFS / Apache Knox** (`driver="hdfs"`, `"webhdfs"`, `"swebhdfs"`, `"httpfs"`) and `<hdfs>` pipeline nodes.
2. **SQL-on-Hadoop Engines**: **Apache Hive / Spark SQL Thrift Server / Impala** (`driver="hive"`, `"hive2"`, `"impala"`, `"sparksql"`) and **Trino** (`driver="trino"`).
3. **HDFS-Staged Bulk Loading**: High-throughput `<sql_bulk stage_store="...">` streaming into Hive/Impala via temporary HDFS files + `LOAD DATA INPATH`.
4. **YARN & Apache Livy Job Submission**: `<hadoop_job>` (and aliases `<livy>`, `<yarn_job>`) with automatic polling and cancellation cleanup.
5. **Enterprise Kerberos & SPNEGO**: Shared `gokrb5/v8` authentication (`krb5_client.go`) supporting keytabs, credential caches (`KRB5CCNAME`), and passwords.

---

## 1. Registering Hadoop Connections (`<databases>`)

```xml
<databases>
    <!-- Native HDFS RPC (supports NameNode HA comma-separated addresses) -->
    <database name="hdfs_rpc"
              driver="hdfs"
              connection_string="hdfs://nn1.corp:8020,nn2.corp:8020/warehouse?user=etl&amp;auth=kerberos&amp;spn=nn/_HOST&amp;keytab=/etc/security/keytabs/etl.keytab&amp;principal=etl&amp;realm=CORP.LOCAL" />

    <!-- WebHDFS / HttpFS / Apache Knox (firewall-friendly HTTP/HTTPS + SPNEGO) -->
    <database name="hdfs_web"
              driver="webhdfs"
              connection_string="https://knox.corp:8443/gateway/default/webhdfs/v1/warehouse?auth=spnego&amp;spn=HTTP/knox.corp" />

    <!-- Apache Hive / Spark Thrift Server / Impala (HiveServer2) -->
    <database name="hive_dw"
              driver="hive"
              workload="hadoop"
              connection_string="hive://etl_user:secret@hiveserver.corp:10000/analytics?auth=LDAP&amp;tls=true&amp;fetch_size=2000" />

    <!-- Trino (querying Hive Metastore / Iceberg / Delta on HDFS) -->
    <database name="trino_dw"
              driver="trino"
              workload="hadoop"
              connection_string="http://etl_user@trino.corp:8080?catalog=hive&amp;schema=analytics" />
</databases>
```

---

## 2. HDFS / WebHDFS File Operations (`<hdfs>`)

Supported operations (`op`): `list`, `stat`, `mkdir`, `get` (`download`), `put` (`upload`), `move` (`rename`), `delete` (`rm`).
All `local_path` values are strictly confined inside `Executor.SetWorkDir(...)` when confinement is enabled.

```xml
<hdfs id="mk_dir" db="hdfs_web" op="mkdir" remote_path="/staging/2026-12-03" />

<hdfs id="upload_csv"
      db="hdfs_web"
      op="put"
      local_path="exports/orders.csv"
      remote_path="/staging/2026-12-03/orders.csv"
      overwrite="true"
      retries="3"
      retry_delay="2s"
      output_variable="uploaded_bytes" />

<hdfs id="list_stage" db="hdfs_web" op="list" remote_path="/staging/2026-12-03" output_variable="stage_files_json" />

<hdfs id="download_out" db="hdfs_web" op="get" remote_path="/output/report.csv" local_path="reports/report.csv" />
```

---

## 3. High-Throughput Hive / Impala Loading (`<sql_bulk stage_store="...">`)

Direct row-by-row `INSERT INTO` statements against Hive/Impala are slow and create small-file fragmentation on HDFS. When `stage_store` points to a registered `hdfs` or `webhdfs` handle, `StreamETL` streams rows directly from any source SQL database into a temporary HDFS file in constant memory and executes `LOAD DATA INPATH`:

```xml
<sql_bulk id="load_orders_to_hive"
          db="oltp_sqlserver"
          target_db="hive_dw"
          target_table="analytics.orders"
          stage_store="hdfs_web"
          stage_prefix="/user/etl/flow_stage"
          stage_format="tsv"
          output_variable="rows_loaded">
    SELECT order_id, customer_id, amount, created_at
    FROM dbo.orders
    WHERE order_date = '{{RunDate}}'
</sql_bulk>
```

---

## 4. Submitting Spark & MapReduce Jobs (`<hadoop_job>`)

### Apache Livy Batch Submission (`engine="livy"` or `<livy>`)

```xml
<hadoop_job id="spark_agg"
            engine="livy"
            url="https://livy.corp:8998"
            auth="spnego"
            spn="HTTP/livy.corp"
            file="hdfs:///apps/spark/daily_agg.jar"
            class_name="com.acme.DailyAggregator"
            args="{{RunDate}},prod"
            queue="etl_batch"
            conf='{"spark.executor.memory":"4g","spark.executor.cores":2}'
            wait="true"
            poll_interval="5s"
            timeout="45m"
            job_id_var="livy_batch_id"
            output_variable="livy_status" />
```

### YARN ResourceManager Submission (`engine="yarn"` or `<yarn_job>`)

```xml
<yarn_job id="yarn_mr"
          url="http://rm.corp:8088"
          queue="etl_batch"
          job_name="nightly_compaction"
          wait="true"
          poll_interval="5s"
          job_id_var="yarn_app_id"
          output_variable="yarn_status">
    <![CDATA[
    {
      "application-type": "MAPREDUCE",
      "am-container-spec": {
        "commands": { "command": "hadoop jar /opt/jobs/compact.jar" }
      }
    }
    ]]>
</yarn_job>
```

When a run is canceled (e.g., via `Executor.CancelRun(runID)` or context timeout), `flow` automatically sends `DELETE /batches/{id}` (Livy) or `PUT /ws/v1/cluster/apps/{id}/state` with `{"state":"KILLED"}` (YARN) to terminate the remote job.
