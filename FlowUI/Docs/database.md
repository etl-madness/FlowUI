# Database Operations in Flow Pipelines 🗄️

Flow features native, pure-Go integration across relational SQL databases, modern Key-Value (KV) stores, **Hadoop HDFS / WebHDFS filesystems**, and **SQL-on-Hadoop analytical engines** (Hive, Spark SQL, Impala, Trino)—enabling direct query execution, transactional grouping, distributed `<lock>` coordination, HDFS file staging, constant-memory bulk data replication (including HDFS-staged `LOAD DATA INPATH`), key-value streaming, and multi-tab spreadsheet generation.

---

## Supported Databases, KV Stores & Hadoop Engines

| Engine / Store | Driver Identifier(s) | Type | Connection String Example | Primary Workload & Capabilities |
| :--- | :--- | :--- | :--- | :--- |
| **PostgreSQL** | `postgres`, `postgresql`, `pq` | Relational SQL | `postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/dbname?sslmode=disable` | OLTP, high-throughput bulk ETL, JSON analytics, advisory `<lock>` |
| **SQLite** | `sqlite`, `sqlite3` | Embedded SQL | `file::memory:?cache=shared` or `./app.db` | Local development, testing, caching, zero-config persistence |
| **MySQL / MariaDB** | `mysql` | Relational SQL | `user:pass@tcp(localhost:3306)/dbname?parseTime=true` | Web OLTP, read replicas, batch ingestion, named `<lock>` |
| **SQL Server** | `sqlserver`, `mssql` | Relational SQL | `sqlserver://sa:pass@localhost:1433?database=dbname` | Enterprise OLTP, analytics, fast bulk copies (`tablock`), `sp_getapplock` |
| **Azure SQL / Entra** | `azuresql` | Cloud SQL | `Server=tcp:myserver.database.windows.net,1433;Database=mydb;fedauth=ActiveDirectoryDefault;` | Passwordless Managed Identity / Entra ID cloud OLTP & data warehousing |
| **Oracle** | `oracle`, `godror` | Relational SQL | `oracle://user:pass@localhost:1521/service_name` | Mission-critical enterprise OLTP, data warehouses |
| **bbolt** | `bbolt`, `bolt` | Embedded KV | `./data/cache.db` | ACID transactions, zero-dependency embedded KV caching |
| **BadgerDB** | `badger`, `badgerdb` | Embedded KV | `./data/badger_dir` | LSM-tree architecture, high-write-throughput embedded KV |
| **Redis / Valkey** | `redis`, `valkey` | Server KV | `redis://:password@localhost:6379/0` or `127.0.0.1:6379` | In-memory caching, pipelined bulk replication, distributed `<lock>` leases |
| **etcd** | `etcd`, `etcdv3` | Distributed KV | `http://127.0.0.1:2379,http://127.0.0.1:22379` | Distributed configuration, prefix scans, consensus `<lock>` mutexes |
| **Hadoop HDFS (RPC)** | `hdfs` | Distributed FS | `hdfs://nn1.corp:8020,nn2.corp:8020/warehouse?user=etl&auth=kerberos&spn=nn/_HOST` | Native NameNode RPC (HA failover + Kerberos SASL) for `<hdfs>` & `<sql_bulk stage_store>` |
| **WebHDFS / Knox** | `webhdfs`, `swebhdfs`, `httpfs` | Distributed FS (HTTP) | `https://knox.corp:8443/gateway/default/webhdfs/v1/warehouse?auth=spnego&spn=HTTP/knox.corp` | Firewall-friendly REST HDFS over HTTP/HTTPS + SPNEGO / Apache Knox Gateway |
| **Hive / Impala / Spark SQL** | `hive`, `hive2`, `impala`, `sparksql` | SQL-on-Hadoop | `hive://etl_user:secret@hiveserver.corp:10000/analytics?auth=LDAP&tls=true&fetch_size=2000` | Pure-Go HiveServer2 Thrift queries (`<sql>`, `<foreach>`, `<excel_write>`) & HDFS-staged `<sql_bulk>` |
| **Trino** | `trino` | Distributed SQL | `http://etl_user@trino.corp:8080?catalog=hive&schema=analytics` | Federated MPP SQL analytics across Hive Metastore, Iceberg, Delta Lake, and RDBMS catalogs |

> [!TIP]
> For an exhaustive reference of all driver options, SSL/TLS certificates, Kerberos keytabs/SPNEGO settings, query pragmas, and multi-scenario connection string examples across all supported engines, see the [Database Connection Strings & Driver Reference Guide](database_connection_strings.md) and the [Hadoop Ecosystem Guide](hadoop.md).

---

## Database Connection Tuning `<database>`

Defined under `<databases>` as child `<database>` elements.
Connection parameters, authentication (including Kerberos/SPNEGO), and pool settings live on the `<database>` definition itself, not on individual `<sql>`, `<kv>`, `<hdfs>`, or `<lock>` steps.

- **`name`**: Unique logical connection identifier referenced by `db`, `target_db`, or `stage_store` on pipeline nodes.
- **`driver`** *(alias `type`)*: Storage or query driver (`sqlserver`, `azuresql`, `sqlite`, `postgres`, `mysql`, `oracle`, `bbolt`, `badger`, `redis`, `etcd`, `hdfs`, `webhdfs`, `swebhdfs`, `httpfs`, `hive`, `hive2`, `impala`, `sparksql`, `trino`).
- **`connection_string`**: Driver-specific DSN, connection URI, local file/directory path, HDFS NameNode/Knox URL, or Hive/Trino endpoint. Supports variable interpolation (e.g. `{{DB_URL}}`).
- **`workload`**: Optional tuning profile label (`oltp`, `bulk`, `analytics`, `batch`, `hadoop`, or `warehouse`).
- **`max_open_conns`**: Maximum number of simultaneous open connections in the pool (SQL & SQL-on-Hadoop engines; defaults to `25`).
- **`max_idle_conns`**: Number of idle connections retained ready for reuse (SQL & SQL-on-Hadoop engines; defaults to `10`).
- **`conn_max_lifetime_seconds`**: Maximum age of a pooled connection before it is recycled (e.g. `300` or `5m`).
- **`conn_max_idle_time_seconds`**: Maximum duration a connection may remain idle in the pool before closing (e.g. `120` or `2m`).
- **`description`**: Optional human-readable description of the target connection.

A workload describes how a connection is expected to behave at runtime so Flow can apply sensible defaults for pool concurrency, idle retention, and connection lifetime:

- **`oltp`**: Short, latency-sensitive reads and writes; moderate open connections and shorter idle retention to minimize cold-start latency.
- **`bulk`**: High-throughput ETL ingestion jobs; favors larger pools and higher concurrency with shorter connection lifetimes to handle heavy churn.
- **`analytics`**: Read-heavy reporting workloads; balances concurrency and connection reuse across parallel query workers.
- **`batch`**: Scheduled, non-interactive jobs that run in bursts; scales up during execution while recycling idle connections promptly afterward.
- **`hadoop`**: Tuned for distributed SQL-on-Hadoop coordinators (`hive`, `hive2`, `impala`, `sparksql`, `trino`), favoring conservative connection counts and longer lifetimes to avoid overwhelming HiveServer2 or Trino coordinators.
- **`warehouse`**: Tuned for MPP and analytical data warehouses with longer-running aggregation queries and controlled concurrency.

These labels are optional metadata; when omitted, the runtime falls back to safe registry defaults, and any explicit `max_open_conns` / `max_idle_conns` / `conn_max_*` attributes take precedence.

### Engine Families & Typical `<database>` Usage
- **Relational SQL (`postgres`, `sqlserver`, `azuresql`, `mysql`, `oracle`, `sqlite`)**: Full `database/sql` pooling, nested savepoint transactions (`<group transaction="true">`), `<sql_bulk>` streaming, and `<lock>` coordination.
- **SQL-on-Hadoop & Federated SQL (`hive`, `hive2`, `impala`, `sparksql`, `trino`)**: Registered as standard SQL `<database>` handles (typically with `workload="hadoop"` or `workload="warehouse"`). Usable directly with `<sql>`, `<foreach>`, `<excel_write>`, `<kv_bulk>`, and as `target_db` in HDFS-staged `<sql_bulk>`.
- **Hadoop Filesystem Stores (`hdfs`, `webhdfs`, `swebhdfs`, `httpfs`)**: Registered under `<databases>` so NameNode HA addresses, Apache Knox gateways, TLS settings, and Kerberos/SPNEGO credentials are configured once and shared across `<hdfs db="...">` operations and `<sql_bulk stage_store="...">` bulk loads. (SQL pool sizing attributes are ignored by filesystem stores.)
- **Key-Value Stores (`bbolt`, `badger`, `redis`, `etcd`)**: Registered under `<databases>` for `<kv>` and `<kv_bulk>` operations; `redis` and `etcd` handles can also back distributed `<lock db="...">` blocks.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="analytics_db"
                  driver="postgres"
                  connection_string="host=localhost port=5432 user={{PG_USER}} password={{PG_PASSWORD}} dbname=analytics sslmode=disable"
                  max_open_conns="25"
                  max_idle_conns="10"
                  conn_max_lifetime_seconds="300"
                  conn_max_idle_time_seconds="120"
                  workload="oltp" />
    </databases>
</pipeline>
```

### Example: Pool Tuning for Bulk ETL
Use a larger pool for high-throughput bulk workloads and a shorter lifetime for transient batch jobs:

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="orders_db"
                  driver="postgres"
                  connection_string="host=oltp.internal port=5432 user={{PG_USER}} password={{PG_PASSWORD}} dbname=orders sslmode=disable"
                  workload="oltp" />
        <database name="warehouse_db"
                  driver="postgres"
                  connection_string="host=warehouse.internal port=5432 user={{PG_USER}} password={{PG_PASSWORD}} dbname=warehouse sslmode=disable"
                  max_open_conns="80"
                  max_idle_conns="20"
                  conn_max_lifetime_seconds="180"
                  workload="bulk" />
    </databases>

    <flow>
        <sql_bulk id="bulk_copy_orders"
                  db="orders_db"
                  target_db="warehouse_db"
                  target_table="orders_fact"
                  batch_size="5000">
            SELECT order_id, customer_id, amount, created_at FROM orders WHERE created_at &gt;= CURRENT_DATE - INTERVAL '7 days';
        </sql_bulk>
    </flow>
</pipeline>
```

---

## Components Backed by `<database>`

### 1. `<sql>` — Relational & SQL-on-Hadoop Queries
Executes SQL scripts, DDL, DML, multi-statement batches, and analytical queries against any relational SQL or **SQL-on-Hadoop** (`hive`, `hive2`, `impala`, `sparksql`, `trino`) `<database>` handle.
- **`db`** *(alias `database`)*: Name of the configured `<database>` connection to execute against.
- **`id`**: Unique identifier for this step.
- **`input_variable`**: *(Optional)* Pipeline variable supplying the SQL query text dynamically when the element body is empty.
- **`output_variable`**: *(Optional)* Pipeline variable where query results (with column headers) or affected row counts are stored.
- **`timeout`**: *(Optional)* Execution timeout duration (e.g. `30s`, `45m`)—especially useful for long-running Hive, Spark SQL, or Trino queries.
- **Intelligent Query vs. DML Classification**: Flow strips SQL line comments (`--`), block comments (`/* ... */`), and `<![CDATA[...]]>` wrappers before classifying statements:
  - **Query Mode**: Statements starting with `SELECT`, `WITH`, `SHOW`, `PRAGMA`, `DESCRIBE`, `EXPLAIN`, or containing row-returning `RETURNING` / `OUTPUT` clauses execute as queries and write formatted results into `output_variable`.
  - **DML / DDL Mode**: Mutating statements (`INSERT`, `UPDATE`, `DELETE`, `MERGE`, `DROP`, `CREATE`, `ALTER`, `TRUNCATE`, `MSCK REPAIR TABLE`, `LOAD DATA`) execute as commands and record the affected row count.

### 2. `<sql_bulk>` — Streaming Bulk Copy & HDFS-Staged Hive/Impala Loads
Streams massive datasets directly from any source SQL `<database>` query into a target table across heterogeneous engines with constant `O(1)` memory usage.
- **`db`** *(alias `database`)*: Source SQL `<database>` connection handle (any relational or SQL-on-Hadoop driver).
- **`target_db`** *(alias `target_database`)*: Destination `<database>` connection handle (defaults to `db` if omitted).
- **`target_table`**: Destination table name (e.g. `dbo.orders_fact` or `analytics.orders`).
- **`batch_size`**: Rows committed per chunk for relational targets (defaults to `10000`).
- **`input_variable`** / **`output_variable`**: *(Optional)* Dynamic source query variable and output variable receiving the total transferred row count.
- **HDFS Staging Attributes (for `hive` / `impala` targets)**:
  - **`stage_store`**: Name of a registered `<database>` handle with driver `hdfs`, `webhdfs`, `swebhdfs`, or `httpfs`. When set, Flow bypasses slow row-by-row `INSERT` statements (and HDFS small-file fragmentation) by streaming query rows in constant memory to a temporary HDFS file and issuing `LOAD DATA INPATH` on `target_db`.
  - **`stage_prefix`**: Temporary HDFS staging directory prefix (defaults to `/user/etl/flow_stage`). Use a directory owned by the HDFS service user with permissions that do not allow public writes; create it and set its permissions on the cluster before use.
  - **`stage_format`**: Delimited file format written to HDFS (`tsv` or `csv`, defaults to `tsv`).
- **SQL Server Bulk Options**: `tablock` (default `true`), `check_constraints`, `fire_triggers`, `keep_nulls`.

> [!TIP]
> For architectural comparisons between `<sql>`, `<sql_bulk>`, and `<foreach>`, refer to the [SQL & SQL Bulk Deep Dive](sql_and_sql_bulk.md).

### 3. `<hdfs>` — HDFS, WebHDFS & Apache Knox File Operations
Performs pure-Go (`CGO_ENABLED=0`) filesystem operations against a `<database>` handle configured with `driver="hdfs"`, `"webhdfs"`, `"swebhdfs"`, or `"httpfs"`. Kerberos SASL, SPNEGO, TLS, and NameNode HA failover are inherited automatically from the referenced `<database>`.
- **`db`** *(aliases `database`, `store`)*: Name of the configured HDFS / WebHDFS `<database>` connection.
- **`op`** *(alias `operation`)*: Filesystem operation: `list`, `stat`, `mkdir`, `get` (`download`), `put` (`upload`), `move` (`rename`), or `delete` (`rm`).
- **`remote_path`** *(alias `path`)*: Target path on HDFS (supports `{{VarName}}` interpolation, e.g. `/staging/{{RunDate}}/orders.csv`).
- **`local_path`** *(aliases `local_file`, `file`)*: Local filesystem path for `get` / `put` transfers (confined to the executor `WorkDir` when sandbox confinement is enabled).
- **`dest_path`** *(aliases `destination`, `to`)*: Destination HDFS path for `move` / `rename` operations.
- **`overwrite`**: Overwrite existing destination file on `put`, `get`, or `move` (`true` / `false`).
- **`recursive`**: Apply `mkdir` or `delete` recursively (`true` / `false`).
- **`output_variable`**: *(Optional)* Variable receiving JSON directory listings (`list`), file metadata JSON (`stat`), or byte counts transferred (`put` / `get`).
- **`timeout`** & **Retry Policy**: Supports `timeout` (e.g. `10m`) plus `retries`, `retry_delay`, `retry_backoff`, `retry_max_delay`, and `retry_on`.

> [!NOTE]
> While `<hdfs>`, `<sql>`, and `<sql_bulk stage_store="...">` reference named `<database>` handles, cluster compute submission nodes—**`<hadoop_job>`**, **`<livy>`**, and **`<yarn_job>`**—submit Spark and MapReduce workloads directly to Apache Livy or YARN ResourceManager REST endpoints via `url="..."`. See the [Hadoop Ecosystem Guide](hadoop.md) and [Hadoop & Livy Job Guide](hadoop_job.md) for compute submission details.

### 4. `<kv>` — Atomic Key-Value Operations
Executes single atomic operations (`get`, `put`/`set`, `delete`/`del`, `scan`/`list`) against `<database>` handles using `bbolt`, `badger`, `redis`, or `etcd`.
- **`db`** *(alias `database`)*: Name of the configured KV `<database>` connection handle.
- **`bucket`**: Target bucket name (`bbolt`, `badger`) or key prefix namespace (`redis`, `etcd`). Defaults to `"default"`.
- **`op`**: Operation type (`get`, `put` / `set`, `delete` / `del`, `scan` / `list`).
- **`key`** / **`value`**: Target key name and payload (for `put` / `set`).
- **`input_variable`** / **`output_variable`**: *(Optional)* Dynamic inline DSL input variable and output variable receiving retrieved payloads.

### 5. `<kv_bulk>` — SQL ↔ Key-Value Bulk Streaming
Streams records in batches between any SQL `<database>` source (including relational RDBMS and SQL-on-Hadoop engines) and a Key-Value `<database>` store—or exports KV buckets into SQL tables.
- **`db`** / **`target_db`**: Source and destination `<database>` handles.
- **`bucket`** / **`target_bucket`** / **`target_table`**: Source/destination KV bucket prefix or destination SQL table.
- **`batch_size`**: Records committed per batch (defaults to `10000`).
- **`input_variable`** / **`output_variable`**: *(Optional)* Dynamic query variable and output variable receiving total transferred record count.

### 6. Control Flow, Excel Reporting & Host Scripts Using `<database>`
Several additional orchestration and reporting nodes bind directly to `<database>` definitions:
- **`<lock db="..." key="..." timeout="30s" ttl="5m">`**: Acquires a distributed mutual-exclusion lock before running nested child steps—backed by `redis`, `etcd`, `postgres` (`pg_try_advisory_lock`), `sqlserver`/`azuresql` (`sp_getapplock`), `mysql` (`GET_LOCK`), or `sqlite`/`oracle` (`flow_locks` lease table). See the [Distributed Lock Guide](lock.md).
- **`<group db="..." transaction="true" | session="true">`**: Wraps child SQL steps in an atomic transaction with dialect-aware nested savepoints (`transaction="true"`), or pins child steps onto a single dedicated connection without starting a transaction (`session="true"`—ideal for session-scoped `SET` parameters in Hive, Impala, or PostgreSQL).
- **`<foreach db="...">`**: Streams rows in constant memory from any relational SQL or SQL-on-Hadoop (`hive`, `impala`, `sparksql`, `trino`) query, binding each row's columns as loop variables.
- **`<excel_write db="...">`**: Executes a SQL or SQL-on-Hadoop query and streams the result set directly into a styled `.xlsx` worksheet tab.
- **`<script language="go">` (`host/db`)**: Embedded Go scripts can look up any registered SQL `<database>` pool at runtime via `db.Get("<name>")`.

---

## Practical Examples

### Example 1: Schema Setup and Data Ingestion (`<sql>`)
Initialize a database table structure and load initial seed data.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="analytics_db"
                  driver="sqlite"
                  connection_string="file::memory:?cache=shared"
                  max_open_conns="25"
                  max_idle_conns="10"
                  conn_max_lifetime_seconds="300"
                  workload="oltp" />
    </databases>
    <flow>
        <sql id="setup_analytics_schema" db="analytics_db">
            CREATE TABLE IF NOT EXISTS page_views (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                url TEXT NOT NULL,
                visitor_ip TEXT,
                viewed_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            );

            INSERT INTO page_views (url, visitor_ip) VALUES
            ('/home', '192.168.1.1'),
            ('/products', '192.168.1.100'),
            ('/checkout', '192.168.1.100');
        </sql>
    </flow>
</pipeline>
```

---

### Example 2: Dynamic Querying with Parameter Interpolation (`<sql>`)
Filter database records dynamically utilizing pipeline variables (note `<variables>` precedes `<databases>` per `pipeline.xsd`).

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="MIN_RATING" type="float" value="4.5" />
        <variable name="LIMIT_COUNT" type="int" value="10" />
    </variables>
    <databases>
        <database name="production_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/prod" />
    </databases>
    <flow>
        <sql id="fetch_top_products" db="production_db" output_variable="RECOMMENDED_PRODUCTS">
            SELECT product_id, title, rating
            FROM store.products
            WHERE rating &gt;= {{MIN_RATING}}
            ORDER BY rating DESC
            LIMIT {{LIMIT_COUNT}};
        </sql>
    </flow>
</pipeline>
```

---

### Example 3: High-Performance Data Archival (`<sql_bulk>`)
Bulk replicate records from a production database directly into a separate analytics cold storage target.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="prod_db" driver="mysql" connection_string="root:secret@tcp(localhost:3306)/prod" />
        <database name="archive_db" driver="sqlite" connection_string="./archive.db" />
    </databases>
    <flow>
        <!-- Stream rows in batches of 5000 directly from source to target -->
        <sql_bulk id="archive_historical_logs"
                  db="prod_db"
                  target_db="archive_db"
                  target_table="historical_logs"
                  batch_size="5000">
            SELECT log_id, event, severity, created_at
            FROM system.logs
            WHERE created_at &lt; DATE_SUB(NOW(), INTERVAL 90 DAY);
        </sql_bulk>
    </flow>
</pipeline>
```

---

### Example 4: Exporting Queries to Multiple Excel Tabs (`<excel_write>`)
Consolidate multiple database reports into separate tabs inside a single `.xlsx` workbook using consecutive `<excel_write>` nodes.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="retail_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/retail" />
    </databases>
    <flow>
        <!-- Tab 1: Store Sales Overview -->
        <excel_write id="write_sales_overview"
                     file="./reports/Retail_Dashboard.xlsx"
                     sheet="Sales Summary"
                     db="retail_db">
            SELECT date_trunc('month', sale_date) AS sale_month, SUM(revenue) AS total_revenue
            FROM sales.daily_ledger
            GROUP BY 1 ORDER BY 1 DESC;
        </excel_write>

        <!-- Tab 2: Best Performing Products -->
        <excel_write id="write_top_inventory"
                     file="./reports/Retail_Dashboard.xlsx"
                     sheet="Top Products"
                     db="retail_db">
            SELECT sku, product_name, units_sold, stock_on_hand
            FROM sales.product_performance
            WHERE units_sold &gt; 500
            ORDER BY units_sold DESC;
        </excel_write>
    </flow>
</pipeline>
```

---

### Example 5: Combined Ingestion, Bulk Replication, and Multi-Tab Reporting
Build a complete end-to-end data staging, bulk copy, and multi-tab Excel dashboard export workflow.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="crm_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/crm" />
        <database name="reporting_warehouse" driver="sqlite" connection_string="./warehouse.db" />
    </databases>
    <flow>
        <!-- 1. Staging tables creation -->
        <sql id="create_staging_structures" db="reporting_warehouse">
            CREATE TABLE IF NOT EXISTS stg_leads (
                lead_id INTEGER,
                company TEXT,
                deal_size REAL,
                stage TEXT
            );
        </sql>

        <!-- 2. Bulk stream dynamic leads data directly to staging database -->
        <sql_bulk id="stage_crm_leads"
                  db="crm_db"
                  target_db="reporting_warehouse"
                  target_table="stg_leads"
                  batch_size="1000">
            SELECT id AS lead_id, company, deal_size, status AS stage
            FROM public.leads
            WHERE status IN ('Qualified', 'Proposal Sent');
        </sql_bulk>

        <!-- 3. Export Summary to Sheet 1 -->
        <excel_write id="report_summary"
                     file="./reports/CRM_Leads_Report.xlsx"
                     sheet="Summary Overview"
                     db="reporting_warehouse">
            SELECT stage, COUNT(lead_id) AS total_leads, SUM(deal_size) AS pipeline_value
            FROM stg_leads
            GROUP BY stage;
        </excel_write>

        <!-- 4. Export Raw Details to Sheet 2 -->
        <excel_write id="report_raw_details"
                     file="./reports/CRM_Leads_Report.xlsx"
                     sheet="Lead Details"
                     db="reporting_warehouse">
            SELECT lead_id, company, deal_size, stage
            FROM stg_leads
            ORDER BY deal_size DESC;
        </excel_write>
    </flow>
</pipeline>
```

---

### Example 6: Reading Excel Data and Writing to a Database (`host/db`)
Extract data from a spreadsheet using `<excel_read>` and write it to a registered `<database>` handle using the embedded Go interpreter (`host/db`).

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="inventory_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/inventory" />
    </databases>
    <flow>
        <!-- 1. Extract spreadsheet data into a pipeline variable containing JSON string -->
        <excel_read id="read_inventory_sheet" file="./uploads/inventory_updates.xlsx" sheet="New_Arrivals" header="true" output_variable="EXCEL_JSON" />

        <!-- 2. Loop over extracted data programmatically and insert/update in database -->
        <script id="upsert_inventory" language="go">
            package main
            import (
                "encoding/json"
                "fmt"
                "host/vars"
                "host/db"
            )

            type Item struct {
                SKU   string  `json:"sku"`
                Name  string  `json:"name"`
                Price float64 `json:"price"`
                Stock int     `json:"stock"`
            }

            func main() {
                jsonData := vars.GetString("EXCEL_JSON")
                var items []Item
                if err := json.Unmarshal([]byte(jsonData), &amp;items); err != nil {
                    panic(err)
                }

                // Retrieve the registered database connection
                conn, err := db.Get("inventory_db")
                if err != nil {
                    panic(err)
                }

                for _, item := range items {
                    _, err := conn.Exec(`
                        INSERT INTO products (sku, name, price, stock)
                        VALUES ($1, $2, $3, $4)
                        ON CONFLICT (sku)
                        DO UPDATE SET price = EXCLUDED.price, stock = EXCLUDED.stock`,
                        item.SKU, item.Name, item.Price, item.Stock,
                    )
                    if err != nil {
                        panic(err)
                    }
                }
                fmt.Printf("Successfully imported %d items from Excel to DB\n", len(items))
            }
        </script>
    </flow>
</pipeline>
```

---

### Example 7: Wrapping SQL Script Blocks inside Transactions (`<group transaction="true">`)
Use `<group>` with `transaction="true"` to wrap multiple SQL operations inside an atomic transaction, ensuring automatic rollback on any failure.

Flow implements a thread-safe transaction stack (`activeTxs`):
- **Nested Transactions**: If an inner `<group transaction="true">` executes against the same database as an outer transaction, Flow automatically provisions a dialect-aware savepoint: ANSI `SAVEPOINT` / `ROLLBACK TO SAVEPOINT` / `RELEASE SAVEPOINT` for PostgreSQL, SQLite, and MySQL; T-SQL `SAVE TRANSACTION` / `ROLLBACK TRANSACTION` for Microsoft SQL Server; and `SAVEPOINT` for Oracle. If the inner group completes successfully, its savepoint is committed/released; if it fails, it rolls back to the savepoint without corrupting the outer transaction.
- **Fail-Safe Defer Rollback**: Any unhandled error, pipeline cancellation, or runtime panic triggers an immediate rollback, popping the transaction stack cleanly and preventing hanging database locks.
- **Transaction Timeout**: Specify `timeout="30s"` on `<group>` so a stuck transaction cannot block connection pools indefinitely.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="finance_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/finance" />
    </databases>
    <flow>
        <!-- Outer transaction boundary with a 30s deadline -->
        <group id="transfer_funds_txn" transaction="true" db="finance_db" timeout="30s" description="Transfers balance safely between accounts">

            <!-- Step 1: Withdraw from Account A -->
            <sql id="withdraw_acc_a" db="finance_db">
                UPDATE accounts SET balance = balance - 250.00 WHERE account_id = 'ACC-001' AND balance &gt;= 250.00;
            </sql>

            <!-- Step 2: Nested transaction block using ANSI SAVEPOINT -->
            <group id="nested_audit_log" transaction="true" db="finance_db">
                <sql id="log_txn_event" db="finance_db">
                    INSERT INTO transactions_ledger (from_account, to_account, amount) VALUES ('ACC-001', 'ACC-002', 250.00);
                </sql>
            </group>

            <!-- Step 3: Deposit into Account B -->
            <sql id="deposit_acc_b" db="finance_db">
                UPDATE accounts SET balance = balance + 250.00 WHERE account_id = 'ACC-002';
            </sql>

        </group>
    </flow>
</pipeline>
```

---

### Example 8: Inserting `<excel_read>` JSON Output Directly Using SQL JSON Parsing
If your database engine supports native JSON functions, pass `output_variable` from `<excel_read>` directly into `<sql>` for set-based insertion.

#### Method A: PostgreSQL (`json_populate_recordset`)
```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="store_db" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/store" />
    </databases>
    <flow>
        <excel_read id="read_catalog_pg" file="./uploads/catalog.xlsx" sheet="Products" header="true" output_variable="CATALOG_JSON" />

        <sql id="import_catalog" db="store_db">
            INSERT INTO store.inventory (sku, name, price)
            SELECT sku, name, price
            FROM json_populate_recordset(NULL::store.inventory, '{{CATALOG_JSON}}');
        </sql>
    </flow>
</pipeline>
```

#### Method B: SQLite (`json_each`)
```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="local_db" driver="sqlite" connection_string="./local.db" />
    </databases>
    <flow>
        <excel_read id="read_users_sqlite" file="./uploads/users.xlsx" sheet="Sheet1" header="true" output_variable="USER_JSON" />

        <sql id="import_users" db="local_db">
            INSERT INTO users (username, role)
            SELECT
                json_extract(value, '$.username') AS username,
                json_extract(value, '$.role') AS role
            FROM json_each('{{USER_JSON}}');
        </sql>
    </flow>
</pipeline>
```

#### Method C: Microsoft SQL Server / Azure SQL (`OPENJSON`)
```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="mssql_db" driver="sqlserver" connection_string="sqlserver://sa:secret@localhost:1433?database=store" />
    </databases>
    <flow>
        <excel_read id="read_catalog_mssql" file="./uploads/catalog.xlsx" sheet="Products" header="true" output_variable="CATALOG_JSON" />

        <sql id="import_catalog_mssql" db="mssql_db">
            INSERT INTO dbo.inventory (sku, name, price)
            SELECT sku, name, price
            FROM OPENJSON('{{CATALOG_JSON}}')
            WITH (
                sku VARCHAR(50) '$.sku',
                name VARCHAR(100) '$.name',
                price DECIMAL(10, 2) '$.price'
            );
        </sql>
    </flow>
</pipeline>
```

---

### Example 9: Key-Value Single Operations (`<kv>`)
Interact with embedded stores (`bbolt`, `badger`) and server instances (`redis`, `etcd`) using either XML attributes or inline DSL syntax.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="local_cache" driver="bbolt" connection_string="./data/cache.db" />
        <database name="redis_pub" driver="redis" connection_string="redis://localhost:6379/0" />
    </databases>
    <flow>
        <!-- Attribute syntax: write and read from bbolt -->
        <kv id="set_cfg" db="local_cache" bucket="settings" op="put" key="max_workers" value="64" />
        <kv id="get_cfg" db="local_cache" bucket="settings" op="get" key="max_workers" output_variable="WORKER_COUNT" />

        <!-- Inline DSL syntax: Redis commands -->
        <kv id="redis_cache_session" db="redis_pub" bucket="sessions">
            set sess:12345 user_session_payload
        </kv>
        <kv id="redis_get_session" db="redis_pub" bucket="sessions" output_variable="SESSION_DATA">
            get sess:12345
        </kv>

        <!-- Prefix Scan & Deletion -->
        <kv id="scan_sessions" db="redis_pub" bucket="sessions" op="scan" key="sess:" output_variable="ACTIVE_SESSIONS" />
        <kv id="delete_session" db="redis_pub" bucket="sessions" op="del" key="sess:12345" />
    </flow>
</pipeline>
```

---

### Example 10: SQL to Key-Value High-Throughput Bulk ETL (`<kv_bulk>`)
Stream key-value projections from a SQL `<database>` straight into Key-Value target buckets in high-speed batches.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <databases>
        <database name="sql_catalog" driver="postgres" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/store" />
        <database name="fast_redis" driver="redis" connection_string="redis://localhost:6379/0" />
        <database name="embedded_badger" driver="badger" connection_string="./data/product_cache" />
    </databases>
    <flow>
        <!-- Replicate product prices directly into Redis cache in chunks of 5000 -->
        <kv_bulk id="bulk_cache_prices"
                 db="sql_catalog"
                 target_db="fast_redis"
                 target_bucket="product_prices"
                 batch_size="5000"
                 output_variable="RECORDS_CACHED">
            SELECT sku, CAST(price AS TEXT) FROM store.products WHERE active = true
        </kv_bulk>

        <!-- Stream lookup values into an embedded BadgerDB LSM store -->
        <kv_bulk id="bulk_seed_badger"
                 db="sql_catalog"
                 target_db="embedded_badger"
                 target_bucket="sku_inventory"
                 batch_size="10000">
            SELECT sku, CAST(quantity AS TEXT) FROM store.inventory
        </kv_bulk>
    </flow>
</pipeline>
```

For dedicated details, driver characteristics, and DSL syntax, refer to the [Key-Value Documentation](kv.md).

---

### Example 11: Hadoop HDFS & WebHDFS / Knox File Operations (`<database driver="hdfs|webhdfs">` + `<hdfs>`)
Register native HDFS NameNode RPC (with HA failover and Kerberos keytab authentication) or firewall-friendly WebHDFS / Apache Knox (SPNEGO) handles under `<databases>`, and reference them from `<hdfs>` steps via `db="..."`.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="RUN_DATE" type="string" value="2026-12-04" />
    </variables>

    <databases>
        <!-- Native HDFS RPC with NameNode HA failover + Kerberos keytab -->
        <database name="hdfs_rpc"
                  driver="hdfs"
                  description="Corporate HDFS NameNode HA pair"
                  connection_string="hdfs://nn1.corp:8020,nn2.corp:8020/warehouse?user=etl&amp;auth=kerberos&amp;spn=nn/_HOST&amp;keytab=/etc/security/keytabs/etl.keytab&amp;principal=etl&amp;realm=CORP.LOCAL" />

        <!-- WebHDFS via Apache Knox Gateway over HTTPS + SPNEGO -->
        <database name="hdfs_knox"
                  driver="webhdfs"
                  description="Knox WebHDFS edge gateway"
                  connection_string="https://knox.corp:8443/gateway/default/webhdfs/v1/warehouse?auth=spnego&amp;spn=HTTP/knox.corp" />
    </databases>

    <flow>
        <!-- Create dated staging directory on HDFS -->
        <hdfs id="mk_stage_dir"
              db="hdfs_knox"
              op="mkdir"
              remote_path="/staging/orders/{{RUN_DATE}}"
              recursive="true" />

        <!-- Upload local CSV extract with automatic retries -->
        <hdfs id="upload_orders_csv"
              db="hdfs_knox"
              op="put"
              local_path="./exports/orders_{{RUN_DATE}}.csv"
              remote_path="/staging/orders/{{RUN_DATE}}/orders.csv"
              overwrite="true"
              retries="3"
              retry_delay="2s"
              output_variable="UPLOADED_BYTES" />

        <!-- Inspect directory contents as JSON via native HDFS RPC -->
        <hdfs id="list_staged_files"
              db="hdfs_rpc"
              op="list"
              remote_path="/staging/orders/{{RUN_DATE}}"
              output_variable="STAGE_FILES_JSON" />
    </flow>
</pipeline>
```

---

### Example 12: SQL-on-Hadoop Analytics & HDFS-Staged Bulk Load (`hive`, `trino` & `<sql_bulk stage_store="...">`)
Stream rows from an OLTP SQL Server database into Apache Hive at high speed using an HDFS staging `<database>` (`stage_store="hdfs_web"` + automatic `LOAD DATA INPATH`), then query the curated partition through Trino and export an Excel summary.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="RUN_DATE" type="string" value="2026-12-04" />
    </variables>

    <databases>
        <!-- Source OLTP SQL Server -->
        <database name="oltp_sqlserver"
                  driver="sqlserver"
                  workload="oltp"
                  connection_string="sqlserver://etl_svc:{{MSSQL_PASS}}@sql01.corp:1433?database=commerce" />

        <!-- WebHDFS handle used as temporary bulk staging storage -->
        <database name="hdfs_web"
                  driver="webhdfs"
                  connection_string="https://knox.corp:8443/gateway/default/webhdfs/v1/warehouse?auth=spnego&amp;spn=HTTP/knox.corp" />

        <!-- Apache HiveServer2 / Impala target warehouse -->
        <database name="hive_dw"
                  driver="hive"
                  workload="hadoop"
                  max_open_conns="10"
                  max_idle_conns="4"
                  conn_max_lifetime_seconds="600"
                  connection_string="hive://etl_svc:{{HIVE_PASS}}@hiveserver.corp:10000/analytics?auth=LDAP&amp;tls=true&amp;fetch_size=5000" />

        <!-- Trino MPP query engine over Hive / Iceberg catalog -->
        <database name="trino_dw"
                  driver="trino"
                  workload="hadoop"
                  connection_string="http://etl_svc@trino.corp:8080?catalog=hive&amp;schema=analytics" />
    </databases>

    <flow>
        <!-- 1. Stream OLTP rows to a temporary HDFS TSV file and execute LOAD DATA INPATH on Hive -->
        <sql_bulk id="stage_orders_to_hive"
                  db="oltp_sqlserver"
                  target_db="hive_dw"
                  target_table="analytics.orders_raw"
                  stage_store="hdfs_web"
                  stage_prefix="/user/etl/flow_stage"
                  stage_format="tsv"
                  output_variable="ROWS_LOADED">
            SELECT order_id, customer_id, region, amount, created_at
            FROM dbo.orders
            WHERE order_date = '{{RUN_DATE}}';
        </sql_bulk>

        <!-- 2. Run federated aggregation query via Trino -->
        <sql id="compute_region_Rollup"
             db="trino_dw"
             timeout="15m"
             output_variable="REGION_SUMMARY">
            SELECT region, COUNT(*) AS order_count, SUM(amount) AS gross_revenue
            FROM hive.analytics.orders_raw
            GROUP BY region
            ORDER BY gross_revenue DESC;
        </sql>

        <!-- 3. Stream Trino query directly to an Excel report -->
        <excel_write id="export_trino_report"
                     db="trino_dw"
                     file="./reports/Hadoop_Daily_Revenue.xlsx"
                     sheet="Regional Revenue">
            SELECT region, COUNT(*) AS order_count, SUM(amount) AS gross_revenue
            FROM hive.analytics.orders_raw
            GROUP BY region
            ORDER BY gross_revenue DESC;
        </excel_write>
    </flow>
</pipeline>
```

---

### Example 13: Distributed Mutual Exclusion with `<lock db="...">`
Prevent overlapping scheduler runs across multiple workers from colliding on shared staging tables or HDFS paths by wrapping critical steps inside `<lock>` backed by a Redis, etcd, or relational `<database>`.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="RUN_DATE" type="string" value="2026-12-04" />
    </variables>

    <databases>
        <database name="coord_redis" driver="redis" connection_string="redis://localhost:6379/0" />
        <database name="warehouse_db" driver="postgres" workload="warehouse" connection_string="postgresql://{{PG_USER}}:{{PG_PASSWORD}}@localhost:5432/dw" />
    </databases>

    <flow>
        <lock id="exclusive_daily_partition_load"
              db="coord_redis"
              key="etl:warehouse:orders:{{RUN_DATE}}"
              timeout="30s"
              ttl="15m">
            <sql id="refresh_daily_partition" db="warehouse_db">
                DELETE FROM mart.orders_daily WHERE order_date = '{{RUN_DATE}}';
                INSERT INTO mart.orders_daily SELECT * FROM stage.orders_daily WHERE order_date = '{{RUN_DATE}}';
            </sql>
        </lock>
    </flow>
</pipeline>
```

---

## Database-Backed Resource Storage & Encryption 🔒

Flow supports loading pipelines, options, and configuration overrides directly from database tables using standard SQL URIs:

```text
sql://<driver>@<dsn>#table=<schema.table>&column=<xml_col>[&key_col=<col>&key=<val>]
```

### Encrypted Storage at Rest
Sensitive database rows containing pipeline logic, connection strings, or variables can be encrypted at rest with AES-256-GCM. Because Flow uses a text-safe armored envelope (`FLOWENC:v1:<base64(...)>`), encrypted payloads can be stored directly into standard database string columns without schema modifications:

* `dbo.flow_pipeline_content` (`[PipelineXML] NVARCHAR(MAX)`)
* `dbo.flow_options_content` (`[OptionsXML] NVARCHAR(MAX)`)
* `dbo.flow_config_content` (`[ConfigXML] NVARCHAR(MAX)`)
* `dbo.flow_template_content` (`[TemplateText] NVARCHAR(MAX)`)

### Executing Encrypted Database Pipelines
At runtime, specify the `-encrypted` flag and provide the decryption key via `-key-file`, `-secure-key`, or the `FLOW_SECURE_KEY` environment variable:

```bash
flow.exe -encrypted -key-file "/etc/flow/master.key" \
         -file "sql://sqlserver@localhost:1433?database=master#table=dbo.flow_pipeline_content&name=production_daily_etl"
```

If the stored record begins with `FLOWENC:v1:`, Flow automatically detects and decrypts the payload before parsing and execution.

For detailed table schemas, SQL Server merge queries, and tooling, refer to:
* [Database-backed Resource Storage Guide](README_DATABASE_XML.md)
* [Cross-Platform Encryption Guide](ENCRYPTION.md)
* [Database Importer Documentation](../db_importer/README_DB_IMPORTER.md)
