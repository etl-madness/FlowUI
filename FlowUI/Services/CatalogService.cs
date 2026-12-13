using FlowUI.Models;

namespace FlowUI.Services;

/// <summary>
/// 1:1 port of go-flow/builder/catalog.go (flow v1.5.0).
/// Provides all 10 categories and 32 Flow pipeline component definitions.
/// </summary>
public sealed class CatalogService
{
    public IReadOnlyList<string> Categories { get; } =
    [
        "Pipeline Setup", "Control Flow", "Database & SQL",
        "Key-Value & Cache", "Hadoop & Big Data", "Template & Transform",
        "File & Storage", "Data Extraction", "Quality & Validation", "Integration & Web"
    ];

    public IReadOnlyList<ComponentMeta> Components { get; }

    public CatalogService()
    {
        Components = BuildCatalog();
    }

    private static readonly HashSet<string> ConfigAllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "variable", "database", "script", "group", "if", "lock", "sql", "kv", "hdfs",
        "template", "file_read", "json_path", "yaml_path", "xml_xpath",
        "assert", "http_client"
    };

    public bool IsAllowedInConfig(ComponentMeta component) =>
        component is not null && ConfigAllowedTypes.Contains(component.Type);

    public bool IsAllowedInConfig(string nodeType) =>
        !string.IsNullOrWhiteSpace(nodeType) && ConfigAllowedTypes.Contains(nodeType.Trim());

    public IReadOnlyList<ComponentMeta> ConfigComponents =>
        Components.Where(IsAllowedInConfig).ToList();

    public ComponentMeta? GetByType(string nodeType) =>
        Components.FirstOrDefault(c => string.Equals(c.Type, nodeType, StringComparison.OrdinalIgnoreCase));

    public ComponentMeta? GetComponent(string nodeType) => GetByType(nodeType);

    public IEnumerable<ComponentMeta> GetByCategory(string category, string? searchFilter = null, bool configOnly = false)
    {
        var query = Components.Where(c => string.Equals(c.Category, category, StringComparison.OrdinalIgnoreCase));
        if (configOnly)
        {
            query = query.Where(IsAllowedInConfig);
        }
        if (!string.IsNullOrWhiteSpace(searchFilter))
        {
            var term = searchFilter.Trim();
            query = query.Where(c =>
                c.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                c.Tag.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                c.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        return query;
    }

    public IReadOnlyList<(string Category, List<ComponentMeta> Items)> GetGroupedByCategory(string? searchFilter = null, bool configOnly = false)
    {
        var result = new List<(string Category, List<ComponentMeta> Items)>();
        foreach (var cat in Categories)
        {
            var items = GetByCategory(cat, searchFilter, configOnly).ToList();
            if (items.Count > 0)
            {
                result.Add((cat, items));
            }
        }
        return result;
    }

    private static AttributeMeta F(
        string name,
        string label,
        string type = "text",
        bool required = false,
        string defaultValue = "",
        string help = "",
        string[]? options = null) => new()
        {
            Name = name,
            Label = label,
            Type = type,
            Required = required,
            Default = defaultValue,
            Help = help,
            Options = options?.ToList()
        };

    private static ComponentMeta C(
        string type,
        string name,
        string category,
        string section,
        string description,
        bool hasContent,
        string contentLabel,
        List<AttributeMeta> attributes,
        string? tag = null) => new()
        {
            Type = type,
            Tag = tag ?? type,
            Name = name,
            Category = category,
            Section = section,
            Description = description,
            HasContent = hasContent,
            ContentLabel = contentLabel,
            Attributes = attributes
        };

    private static List<AttributeMeta> RetryPolicyFields() =>
    [
        F("retries", "Retries", "int", false, "0", "Number of retry attempts on transient failures"),
        F("retry_delay", "Retry Delay", "text", false, "500ms", "Initial backoff delay between retries (e.g. 500ms, 2s, 10s)"),
        F("retry_backoff", "Retry Backoff", "select", false, "exponential", "Backoff strategy: exponential (default), linear, or fixed", ["exponential", "linear", "fixed"]),
        F("retry_max_delay", "Retry Max Delay", "text", false, "", "Maximum cap on backoff delay (e.g. 30s, 2m)"),
        F("retry_on", "Retry On Error Classes", "text", false, "", "Comma-separated ErrorClass values to retry (e.g. database,http,filesystem)")
    ];

    private static List<AttributeMeta> WithRetryPolicy(List<AttributeMeta> fields)
    {
        fields.AddRange(RetryPolicyFields());
        return fields;
    }

    private static List<AttributeMeta> BuildHadoopJobFields(string defaultEngine, bool includeEngine)
    {
        var fields = new List<AttributeMeta>
        {
            F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration")
        };

        if (includeEngine)
        {
            fields.Add(F("engine", "Execution Engine", "select", false, defaultEngine,
                "Target REST API engine: livy (Spark batches) or yarn (ResourceManager)", ["livy", "yarn"]));
        }

        fields.AddRange(
        [
            F("url", "Cluster Endpoint URL", "text", true, "", "Base Livy URL (e.g. https://livy.corp:8998) or YARN RM URL (http://rm.corp:8088)"),
            F("job_name", "Job / Application Name", "text", false, "", "Display name for the batch or YARN application"),
            F("queue", "YARN Queue", "text", false, "", "YARN scheduler queue name (e.g. etl_batch, production)")
        ]);

        if (!string.Equals(defaultEngine, "yarn", StringComparison.OrdinalIgnoreCase))
        {
            fields.AddRange(
            [
                F("file", "Application File (.jar / .py)", "text", false, "", "(Livy) Path to Spark JAR or PySpark script (e.g. hdfs:///apps/spark/etl.jar)"),
                F("class_name", "Main Class Name", "text", false, "", "(Livy) Main class for Scala/Java JAR jobs (e.g. com.acme.DailyETL)"),
                F("args", "Job Arguments", "text", false, "", "(Livy) JSON array ([\"2026-12-03\",\"prod\"]) or comma-separated arguments"),
                F("conf", "Spark Conf JSON", "text", false, "", "(Livy) JSON object of Spark properties (e.g. {\"spark.executor.memory\":\"4g\"})")
            ]);
        }

        fields.AddRange(
        [
            F("auth", "Authentication", "select", false, "none", "Authentication mode: none, basic, or spnego/kerberos", ["none", "basic", "spnego", "kerberos"]),
            F("user", "Username", "text", false, "", "Username for basic auth or Kerberos password login"),
            F("password", "Password", "text", false, "", "Password for basic auth (supports {{Variables}})"),
            F("spn", "Kerberos SPN", "text", false, "", "SPNEGO Service Principal Name (e.g. HTTP/livy.corp.local)"),
            F("keytab", "Kerberos Keytab", "text", false, "", "Path to Kerberos keytab file (falls back to KRB5_KTNAME)"),
            F("ccache", "Kerberos CCache", "text", false, "", "Path to Kerberos credential cache (falls back to KRB5CCNAME)"),
            F("principal", "Kerberos Principal", "text", false, "", "Kerberos principal name (e.g. etl_svc)"),
            F("realm", "Kerberos Realm", "text", false, "", "Kerberos realm (e.g. CORP.LOCAL)"),
            F("krb5_conf", "krb5.conf Path", "text", false, "", "Path to krb5.conf (defaults to /etc/krb5.conf)"),
            F("tls_insecure_skip_verify", "Skip TLS Verify", "select", false, "false", "Skip TLS certificate verification for self-signed endpoints", ["false", "true"]),
            F("wait", "Wait for Completion", "select", false, "true", "Poll until terminal state (true) or return after submission (false)", ["true", "false"]),
            F("poll_interval", "Poll Interval", "text", false, "3s", "Polling frequency while waiting (e.g. 3s, 5s, 10s)"),
            F("timeout", "Timeout Duration", "text", false, "30m", "Overall deadline before automatically canceling/killing remote job"),
            F("job_id_var", "Job ID Variable", "text", false, "", "Variable receiving the Livy batch ID or YARN application-id"),
            F("output_variable", "Output Variable", "text", false, "", "Variable receiving the final status JSON response"),
            F("description", "Description", "text", false, "", "Human-readable description of this Hadoop job step")
        ]);

        return WithRetryPolicy(fields);
    }

    private static ComponentMeta BuildTemplateComponent(
        string type, string name, string description, string contentLabel, string outHelp, string fileLabel, string fileHelp, string defaultEngine) =>
        C(type, name, "Template & Transform", "flow", description, true, contentLabel,
        [
            F("id", "Step ID", "text", true, "", "Unique step ID"),
            F("output_variable", "Output Variable", "text", false, "", outHelp),
            F("file", fileLabel, "text", false, "", fileHelp),
            F("name", "Template Name", "text", false, "", "Optional template identifier during parsing"),
            F("engine", "Template Engine", "select", false, defaultEngine, "Template engine type", ["text", "html"]),
            F("mode", "Logging Mode", "select", false, "text", "Output logging mode: text or summary", ["text", "summary"]),
            F("description", "Description", "text", false, "", "Human-readable description of this template step")
        ]);

    private static ComponentMeta BuildPathExtractionComponent(
        string type, string name, string description, string inputLabel, string pathAttrName, string pathLabel, string pathHelp, string defaultMode, string[] modeOptions, string? tag = null) =>
        C(type, name, "Data Extraction", "flow", description, false, "",
        [
            F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
            F("input_variable", inputLabel, "text", false, "", "Variable holding raw input payload (required if file is omitted)"),
            F(pathAttrName, pathLabel, "text", true, "", pathHelp),
            F("output_variable", "Output Variable", "text", true, "", "Variable receiving extracted results"),
            F("mode", "Output Mode", "select", false, defaultMode, "", modeOptions),
            F("file", "Source File Path", "text", false, "", "Optional path to source file on disk instead of input_variable"),
            F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
        ], tag);

    private static List<ComponentMeta> BuildCatalog() =>
    [
        // 1. Pipeline Setup
        C("variable", "Variable", "Pipeline Setup", "variables",
            "Initializes a named pipeline variable with explicit type conversion and variable interpolation support.", false, "",
            [
                F("id", "Identifier", "text", false, "", "Optional unique identifier for the variable definition"),
                F("name", "Variable Name", "text", true, "", "Unique variable name accessed via {{Name}}"),
                F("value", "Value", "text", true, "", "Initial variable value"),
                F("type", "Data Type", "select", false, "string", "", ["string", "int", "bool", "float", "datetime", "date"]),
                F("description", "Description", "text", false, "", "Human-readable description of the variable")
            ]),
        C("database", "Database Connection", "Pipeline Setup", "databases",
            "Defines a named database or storage connection pool (SQL, KV, HDFS/WebHDFS, Hive/Impala/SparkSQL, Trino).", false, "",
            [
                F("name", "Connection Name", "text", true, "", "Unique connection name referenced by db attribute"),
                F("driver", "Driver", "select", true, "sqlserver", "", ["sqlserver", "azuresql", "sqlite", "postgres", "mysql", "oracle", "bbolt", "badger", "redis", "etcd", "hdfs", "webhdfs", "swebhdfs", "httpfs", "hive", "hive2", "impala", "sparksql", "trino"]),
                F("connection_string", "Connection String / DSN", "text", true, "", "Driver-specific connection string or path. Supports {{Variables}}"),
                F("workload", "Workload Profile", "select", false, "", "Workload tuning profile for connection pool defaults (oltp, bulk, analytics, batch, hadoop, warehouse)", ["", "oltp", "bulk", "analytics", "batch", "hadoop", "warehouse"]),
                F("max_open_conns", "Max Open Conns", "int", false, "25"),
                F("max_idle_conns", "Max Idle Conns", "int", false, "10"),
                F("conn_max_lifetime_seconds", "Max Lifetime (sec or duration)", "text", false, "300", "Maximum duration a connection is recycled (e.g. 300 or 5m)"),
                F("conn_max_idle_time_seconds", "Max Idle Time (sec or duration)", "text", false, "", "Maximum duration an idle connection stays in pool"),
                F("description", "Description", "text", false, "", "Description of the database connection")
            ]),
        C("preflight", "Preflight Container", "Pipeline Setup", "preflight",
            "A container for pre-execution quality gates, environment readiness checks, and assertions.", false, "",
            [F("id", "Step ID", "text", false, "", "Identifier for preflight group")]),

        // 2. Control Flow
        C("script", "Script Execution", "Control Flow", "flow",
            "Executes dynamic code with cross-platform runtimes (Go, Lua, PowerShell Core, Windows PowerShell, Bash, POSIX sh, Cmd, Git-Bash, Zsh, .NET Script).",
            true, "Inline script code executed by the chosen interpreter runtime. Supports variable interpolation and host APIs.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and telemetry"),
                F("language", "Script Language / Runtime", "select", true, "powershell", "Target interpreter runtime (e.g. go, lua, pwsh, powershell, bash, sh)", ["powershell", "pwsh", "shell", "bash", "cmd", "go", "lua", "git-bash", "zsh", "dotnet-script", "csx"]),
                F("file_path", "Script File Path", "text", false, "", "Optional external script file path (alias file / path)"),
                F("input_variable", "Input Script Variable", "text", false, "", "Optional pipeline variable providing script code dynamically"),
                F("output_variable", "Output Variable", "text", false, "", "Variable name receiving script stdout/stderr output"),
                F("description", "Description", "text", false, "", "Human-readable explanation of script action")
            ])),
        C("group", "Execution Group", "Control Flow", "flow",
            "Groups pipeline steps together with transaction boundaries, pinned DB sessions, and conditional execution.", false, "",
            [
                F("id", "Group ID", "text", true, "", "Unique group step identifier"),
                F("transaction", "Transactional", "bool", false, "false", "Wraps child steps in an atomic database transaction with savepoint nesting", ["true", "false"]),
                F("session", "Pin Session", "bool", false, "false", "Pins a single database session across child steps without opening a transaction", ["true", "false"]),
                F("db", "Database Connection", "text", false, "", "Database connection name for transaction group and savepoint scoping"),
                F("timeout", "Timeout Duration", "text", false, "", "Group or transaction execution deadline duration (e.g. 30s, 5m)"),
                F("condition", "Condition Expression", "text", false, "", "Inline boolean expression evaluated before execution"),
                F("input_variable", "Condition Variable", "text", false, "", "Pipeline variable name evaluated before executing child steps"),
                F("equals", "Expected Value", "text", false, "", "Expected variable value required for execution"),
                F("description", "Description", "text", false, "", "Description of the group block")
            ]),
        C("if", "Conditional Branch", "Control Flow", "flow",
            "Evaluates an expression or variable equality to execute steps in <then> and <else> branches.", false, "",
            [
                F("id", "Condition ID", "text", true, "", "Unique step ID"),
                F("input_variable", "Input Variable", "text", false, "", "Variable name evaluated for branch execution"),
                F("equals", "Equals Value", "text", false, "", "Expected target value for truthy branch"),
                F("condition", "Condition Expression", "text", false, "", "Dynamic boolean or template expression"),
                F("description", "Description", "text", false, "", "Description of the conditional logic")
            ]),
        C("foreach", "Foreach Loop", "Control Flow", "flow",
            "Iterates over rows returned by a SQL query with constant-memory streaming or optional buffering.",
            true, "SQL driver query that returns rows to iterate over (e.g. SELECT id, name FROM items).",
            [
                F("id", "Loop ID", "text", true, "", "Unique step ID"),
                F("db", "Database Connection", "text", true, "", "Database connection name executing driver query"),
                F("stream", "Streaming Mode", "bool", false, "true", "Constant-memory streaming cursor mode", ["true", "false"]),
                F("buffer", "Buffer In-Memory", "bool", false, "false", "Opt-in in-memory buffering to read rows upfront", ["true", "false"]),
                F("mode", "Execution Mode", "select", false, "stream", "Loop execution mode", ["stream", "buffer"]),
                F("input_variable", "Input Query Variable", "text", false, "", "Optional variable containing the driver SQL query text"),
                F("language", "Driver Language", "select", false, "sql", "Driver query language runtime", ["sql"]),
                F("description", "Description", "text", false, "", "Description of the loop")
            ]),
        C("while", "While Loop", "Control Flow", "flow",
            "Executes inner steps repeatedly while a condition expression or variable check remains true.", false, "",
            [
                F("id", "Loop ID", "text", true, "", "Unique step ID"),
                F("condition", "Condition Expression", "text", false, "", "Loop while this condition is true"),
                F("input_variable", "Input Variable", "text", false, "", "Variable name evaluated before each iteration"),
                F("equals", "Equals Value", "text", false, "", "Loop while input_variable equals this value"),
                F("max_iterations", "Max Iterations", "int", false, "1000", "Infinite loop guard ceiling"),
                F("description", "Description", "text", false, "", "Description of the while loop")
            ]),
        C("parallel", "Parallel Execution", "Control Flow", "flow",
            "Executes child branches or tasks concurrently across multiple goroutines with synchronization.", false, "",
            [
                F("id", "Parallel Step ID", "text", false, "", "Optional step ID"),
                F("max_threads", "Max Threads", "int", false, "4", "Max concurrent worker threads"),
                F("description", "Description", "text", false, "", "Description of parallel block")
            ]),
        C("lock", "Distributed Lock", "Control Flow", "flow",
            "Mutual-exclusion container that acquires a distributed lock (Redis, etcd, Postgres, MSSQL, MySQL, SQLite/Oracle) before executing child steps.", false, "",
            [
                F("id", "Lock Step ID", "text", true, "", "Unique step ID for this lock block"),
                F("db", "Lock Store / Database", "text", true, "", "Connection name in <databases> backing the lock (Redis, etcd, Postgres, MSSQL, MySQL, SQLite, Oracle)"),
                F("key", "Lock Key", "text", true, "", "Logical resource lock key (supports {{Variables}}, e.g. etl:orders:{{RunDate}})"),
                F("timeout", "Acquire Timeout", "text", false, "30s", "Maximum time to wait to acquire the lock before failing (e.g. 30s, 2m)"),
                F("ttl", "Lock Lease TTL", "text", false, "5m", "Lease time-to-live for distributed lock expiration (e.g. 1m, 5m)"),
                F("description", "Description", "text", false, "", "Human-readable description of this lock scope")
            ]),

        // 3. Database & SQL
        C("sql", "SQL Query / Command", "Database & SQL", "flow",
            "Executes a SQL statement or query with variable binding and optional result mapping.",
            true, "Raw SQL query or DDL command. Variable interpolation e.g. {{TableName}} supported.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID"),
                F("db", "Database Connection", "text", true, "", "Connection name declared in <databases>"),
                F("input_variable", "Input Query Variable", "text", false, "", "Optional variable providing SQL query text dynamically"),
                F("output_variable", "Output Variable", "text", false, "", "Variable name receiving query result or affected row count"),
                F("timeout", "Timeout Duration", "text", false, "", "Statement execution timeout duration (e.g. 30s, 45m)"),
                F("description", "Description", "text", false, "", "Human-readable description of this SQL step")
            ])),
        C("sql_bulk", "SQL Bulk Insert / Copy", "Database & SQL", "flow",
            "High-performance bulk stream copy of rows from a source SQL query directly into a destination table (including HDFS-staged Hive/Impala loads).",
            true, "Source extraction SQL query that pipes rows directly into the destination table.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID"),
                F("db", "Source Database", "text", true, "", "Source database connection handle declared in <databases>"),
                F("target_table", "Target Table", "text", true, "", "Destination table name receiving bulk inserts"),
                F("target_db", "Target Database", "text", false, "", "Destination database connection handle (defaults to source db)"),
                F("batch_size", "Batch Size", "int", false, "10000", "Number of rows committed per network chunk"),
                F("input_variable", "Input Query Variable", "text", false, "", "Optional variable supplying source SQL query string"),
                F("output_variable", "Output Variable", "text", false, "", "Stores total number of rows streamed to destination"),
                F("stage_store", "HDFS Stage Store", "text", false, "", "Registered hdfs/webhdfs connection for HDFS-staged Hive/Impala LOAD DATA INPATH"),
                F("stage_prefix", "HDFS Stage Prefix", "text", false, "/user/etl/flow_stage", "Private HDFS directory prefix for temporary staged files"),
                F("stage_format", "HDFS Stage Format", "select", false, "tsv", "Delimited file format for HDFS staging (tsv or csv)", ["tsv", "csv"]),
                F("tablock", "Table Lock (MSSQL)", "bool", false, "true", "(SQL Server) Acquires table-level lock", ["true", "false"]),
                F("check_constraints", "Check Constraints", "bool", false, "false", "(SQL Server) Validates foreign keys/check constraints", ["true", "false"]),
                F("fire_triggers", "Fire Triggers", "bool", false, "false", "(SQL Server) Fires insert triggers on target table", ["true", "false"]),
                F("keep_nulls", "Keep Nulls", "bool", false, "false", "(SQL Server) Preserves incoming NULLs", ["true", "false"]),
                F("timeout", "Timeout Duration", "text", false, "", "Bulk copy operation timeout duration"),
                F("description", "Description", "text", false, "", "Human-readable description of bulk stream copy")
            ])),

        // 4. Key-Value & Cache
        C("kv", "Key-Value Store", "Key-Value & Cache", "flow",
            "Executes atomic key-value operations (get, put/set, delete/del, scan/list) against embedded (bbolt, BadgerDB) or remote (Redis, etcd) databases.",
            true, "Optional inline DSL commands (e.g. SET mykey 'myval' or GET mykey). Overrides op/key/value attributes if provided.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for execution tracking"),
                F("db", "KV Connection", "text", true, "", "Database connection name configured with a KV driver (bbolt, badger, redis, etcd)"),
                F("op", "Operation", "select", false, "get", "Atomic operation", ["get", "put", "delete", "scan"]),
                F("bucket", "Bucket / Keyspace", "text", false, "default", "Bucket name (bbolt/BadgerDB) or key prefix namespace (Redis/etcd)"),
                F("key", "Key", "text", false, "", "Target record key (supports {{VarName}})"),
                F("value", "Value", "text", false, "", "Value payload for write operations (supports JSON, strings, {{VarName}})"),
                F("input_variable", "Input DSL Variable", "text", false, "", "Optional variable containing dynamic command DSL text"),
                F("output_variable", "Output Variable", "text", false, "", "Variable name receiving retrieved value or execution output"),
                F("description", "Description", "text", false, "", "Human-readable description of this KV operation")
            ])),
        C("kv_bulk", "KV Bulk Operations", "Key-Value & Cache", "flow",
            "Streams bulk SQL records into KV buckets or exports KV buckets into SQL tables.",
            true, "Optional source SQL query when streaming from SQL into a KV store.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID"),
                F("db", "Source Connection", "text", true, "", "Source SQL or KV connection handle"),
                F("target_db", "Target Connection", "text", false, "", "Destination KV or SQL connection handle"),
                F("bucket", "Source Bucket", "text", false, "default", "Source bucket or key prefix"),
                F("target_bucket", "Target Bucket", "text", false, "", "Destination KV bucket or prefix"),
                F("target_table", "Target SQL Table", "text", false, "", "Destination SQL table for KV-to-SQL bulk export"),
                F("batch_size", "Batch Size", "int", false, "10000", "Number of records committed per batch"),
                F("input_variable", "Input Query Variable", "text", false, "", "Variable containing source extraction SQL query string"),
                F("output_variable", "Output Variable", "text", false, "", "Variable receiving count of written records"),
                F("description", "Description", "text", false, "", "Description of the bulk KV step")
            ])),

        // 5. Hadoop & Big Data
        C("hdfs", "HDFS / WebHDFS Operation", "Hadoop & Big Data", "flow",
            "Performs pure-Go HDFS / WebHDFS / Apache Knox filesystem operations (list, stat, mkdir, get, put, move, delete) with Kerberos/SPNEGO support.",
            false, "",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("db", "HDFS Store Connection", "text", true, "", "Connection name in <databases> with driver hdfs, webhdfs, swebhdfs, or httpfs"),
                F("op", "Operation", "select", true, "list", "Filesystem operation: list, stat, mkdir, get (download), put (upload), move, delete", ["list", "stat", "mkdir", "get", "put", "move", "delete"]),
                F("remote_path", "Remote HDFS Path", "text", true, "", "Target HDFS path (supports {{Variables}}, e.g. /staging/{{RunDate}}/orders.csv)"),
                F("local_path", "Local File Path", "text", false, "", "Local file path for get/put operations"),
                F("dest_path", "Destination HDFS Path", "text", false, "", "Destination HDFS path for move/rename operations"),
                F("overwrite", "Overwrite Existing", "select", false, "false", "Overwrite destination file on put/get/move", ["false", "true"]),
                F("recursive", "Recursive", "select", false, "false", "Apply delete or mkdir recursively", ["false", "true"]),
                F("output_variable", "Output Variable", "text", false, "", "Variable receiving JSON listing, stat metadata, or bytes transferred"),
                F("timeout", "Timeout Duration", "text", false, "", "Operation timeout duration (e.g. 2m, 10m)"),
                F("description", "Description", "text", false, "", "Human-readable description of this HDFS step")
            ])),
        C("hadoop_job", "Hadoop Job (Livy / YARN)", "Hadoop & Big Data", "flow",
            "Submits, polls, and cancels batch workloads on Hadoop clusters via Apache Livy (Spark) or YARN ResourceManager REST API.",
            true, "Optional raw JSON request body (overrides structured file/class_name/args/conf attributes). Supports {{Variables}}.",
            BuildHadoopJobFields("livy", includeEngine: true)),
        C("livy", "Apache Livy Spark Batch", "Hadoop & Big Data", "flow",
            "Dedicated Apache Livy Spark batch submission node (alias for <hadoop_job engine=\"livy\">) for Scala/Java JAR and PySpark jobs.",
            true, "Optional raw Livy /batches JSON body (for jars, pyFiles, driverMemory, numExecutors, etc.). Supports {{Variables}}.",
            BuildHadoopJobFields("livy", includeEngine: false)),
        C("yarn_job", "YARN Application Job", "Hadoop & Big Data", "flow",
            "Dedicated YARN ResourceManager REST API submission node (alias for <hadoop_job engine=\"yarn\">) for MapReduce and custom YARN apps.",
            true, "YARN application submission JSON payload (wrap in <![CDATA[ ... ]]>). application-id, queue, and application-name are auto-populated if omitted.",
            BuildHadoopJobFields("yarn", includeEngine: false)),

        // 6. Template & Transform
        BuildTemplateComponent("template", "Template Generator",
            "Renders text, SQL queries, or configurations using Go text/template with custom pipeline helpers.",
            "Template content. Access variables via {{.VarName}} and built-in functions.",
            "Variable name receiving rendered string output", "Source Template File", "External template file path", "text"),
        BuildTemplateComponent("template_html", "HTML Template",
            "Safely renders contextual HTML templates with automatic escaping for reports and emails.",
            "HTML template body with Go html/template syntax.",
            "Variable name receiving rendered HTML output", "Source / Output HTML File", "External HTML template file path", "html"),
        BuildTemplateComponent("html_template", "HTML Template (Alias)",
            "Safely renders contextual HTML templates with automatic escaping for reports and emails (alias for template_html).",
            "HTML template body with Go html/template syntax.",
            "Variable name receiving rendered HTML output", "Source / Output HTML File", "External HTML template file path", "html"),

        // 7. File & Storage
        C("file_read", "Read File", "File & Storage", "flow",
            "Reads file contents from disk into a pipeline variable.", false, "",
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("path", "File Path", "text", true, "", "Path to input file on disk (supports {{Variables}})"),
                F("output_variable", "Output Variable", "text", true, "", "Variable name receiving file contents"),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]),
        C("file_save", "Save File", "File & Storage", "flow",
            "Writes variable text, bytes, or inline content to a file on disk.",
            true, "Inline text payload to write if input_variable is not specified.",
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("path", "File Path", "text", true, "", "Destination file path on disk (supports {{Variables}})"),
                F("input_variable", "Input Variable", "text", false, "", "Variable containing text payload to write"),
                F("append", "Append Mode", "select", false, "false", "Appends to existing file when true; overwrites when false", ["false", "true"]),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]),
        C("excel_read", "Excel Read (.xlsx)", "File & Storage", "flow",
            "Parses Excel worksheets into structured pipeline rows and variables.", false, "",
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("file", "Excel File Path", "text", true, "", "Path to .xlsx file on disk (supports {{Variables}})"),
                F("sheet", "Sheet Name", "text", false, "Sheet1", "Target worksheet name to read"),
                F("header", "Has Header Row", "select", false, "true", "Whether first row contains column header keys for JSON objects", ["true", "false"]),
                F("output_variable", "Output Variable", "text", true, "", "Variable name receiving extracted rows as JSON array"),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]),
        C("excel_write", "Excel Write (.xlsx)", "File & Storage", "flow",
            "Exports SQL query results into styled multi-tab Excel spreadsheets.",
            true, "SQL query to extract rows for the worksheet (e.g. SELECT * FROM customers).",
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("file", "Target Excel File", "text", true, "", "Path to write destination .xlsx file"),
                F("sheet", "Sheet Name", "text", false, "Sheet1", "Target worksheet name to write"),
                F("db", "Database Connection", "text", true, "", "Database connection name executing source export query"),
                F("input_variable", "Input Query Variable", "text", false, "", "Optional variable containing the SQL query to execute"),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]),

        // 8. Data Extraction
        BuildPathExtractionComponent("json_path", "JSON Path Extraction",
            "Queries JSON strings or documents using JSONPath expressions.",
            "Input JSON Variable", "path", "JSONPath Expression", "e.g. $.items[*].id", "value", ["value", "json", "json_array"]),
        BuildPathExtractionComponent("yaml_path", "YAML Path Extraction",
            "Extracts scalar or complex structures from YAML strings and manifests.",
            "Input YAML Variable", "path", "Path Expression", "e.g. $.spec.replicas", "value", ["value", "json", "json_array", "yaml"]),
        BuildPathExtractionComponent("xml_xpath", "XML XPath Extraction",
            "Evaluates XPath expressions against XML documents.",
            "Input XML Variable", "xpath", "XPath Query", "e.g. //book/title/text()", "text", ["text", "xml", "json_array"]),
        BuildPathExtractionComponent("xml_path", "XML Path Extraction",
            "Evaluates XPath expressions against XML documents (alias for xml_xpath).",
            "Input XML Variable", "xpath", "XPath Query", "e.g. //book/title/text()", "text", ["text", "xml", "json_array"], tag: "xml_xpath"),

        // 9. Quality & Validation
        C("assert", "Assertion Check", "Quality & Validation", "preflight",
            "Enforces data quality rules and halts, warns, or sets a failure variable if a check fails.", false, "",
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("input_variable", "Input Variable to Evaluate", "text", true, "", "Variable name in pipeline registry to test (e.g. ENV, RECORD_COUNT)"),
                F("equals", "Expected Value", "text", false, "", "Expected comparison value"),
                F("operator", "Comparison Operator", "select", false, "==", "Comparison operator (defaults to ==)", ["==", "!=", ">", ">=", "<", "<=", "contains", "regex"]),
                F("message", "Failure Message", "text", false, "", "Custom error or warning message logged when assertion fails"),
                F("on_failure", "On Failure Action", "select", false, "halt", "halt stops execution; warn/continue logs warning and proceeds; set_var sets output_variable", ["halt", "warn", "continue", "set_var"]),
                F("output_variable", "Failure Flag Variable", "text", false, "", "Optional variable name set when assertion fails"),
                F("fail_val", "Failure Flag Value", "text", false, "true", "Value assigned to output_variable on failure"),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]),

        // 10. Integration & Web
        C("kafka", "Kafka Read / Write", "Integration & Web", "flow",
            "Reads a bounded Kafka batch into a variable or database (with consumer groups, non-committing peeks, and clean idle_timeout polls), or publishes messages from a variable or database SELECT.",
            true, "SELECT query returning key, value, headers, and timestamp columns for a database write source; leave empty for variable writes and all reads.",
            [
                F("id", "Step ID", "text", false, "", "Optional node ID; generated when omitted"),
                F("operation", "Operation", "select", true, "read", "Required: read or write", ["read", "write"]),
                F("brokers", "Bootstrap Brokers", "text", true, "", "Required comma-separated host:port bootstrap addresses; supports {{Variables}}"),
                F("topic", "Topic", "text", true, "", "Required topic name; supports {{Variables}}"),
                F("group", "Consumer Group", "text", false, "", "Consumer group for reads: required when commit_offsets is true (default), optional when commit_offsets is false; supports {{Variables}}"),
                F("start_offset", "Start Offset", "select", false, "", "Reads only: earliest (default) or latest when no committed offset exists, it is out of range, or group is omitted", ["", "earliest", "latest"]),
                F("commit_offsets", "Commit Offsets", "bool", false, "", "Reads only: commit read offsets on success (default true); set false to peek or replay messages without advancing offsets"),
                F("output_variable", "Output Variable", "text", false, "", "Read destination: JSON message array, also stored in LAST_OUTPUT; supply this or db and target_table"),
                F("input_variable", "Input Variable", "text", false, "", "Write source: JSON message array; supply this or db and a SELECT query"),
                F("db", "Database Connection", "text", false, "", "Registered database for a read destination (with target_table) or write SELECT source"),
                F("target_table", "Target Table", "text", false, "", "Pre-existing table for database reads; supports {{Variables}}"),
                F("timeout", "Timeout", "text", false, "", "Overall operation timeout, default 30s; reaching timeout fails the node"),
                F("idle_timeout", "Idle Timeout", "text", false, "", "Optional read poll wait duration (<= timeout, e.g. 500ms, 2s); after broker/topic readiness and any group assignment succeed, an empty poll completes cleanly with 0 messages"),
                F("max_messages", "Max Messages", "int", false, "", "Maximum messages per execution; default 100, maximum 10000"),
                F("max_message_bytes", "Max Message Bytes", "int", false, "", "Maximum accounted size per message, default 1 MiB; must not exceed max_batch_bytes"),
                F("max_batch_bytes", "Max Batch Bytes", "int", false, "", "Maximum accounted batch size; default 4 MiB, maximum 64 MiB"),
                F("tls", "TLS", "bool", false, "", "Enable TLS (default false) with certificate verification; required for SASL"),
                F("tls_ca_file", "TLS CA File", "text", false, "", "Optional PEM CA bundle path added to system roots; supports {{Variables}} and working-directory confinement"),
                F("tls_cert_file", "TLS Certificate File", "text", false, "", "Optional PEM client certificate; supply both tls_cert_file and tls_key_file"),
                F("tls_key_file", "TLS Key File", "text", false, "", "Optional PEM client key; supply both tls_cert_file and tls_key_file"),
                F("tls_server_name", "TLS Server Name", "text", false, "", "Optional TLS server-name override; supports {{Variables}}"),
                F("sasl_mechanism", "SASL Mechanism", "text", false, "", "PLAIN, SCRAM-SHA-256, or SCRAM-SHA-512 (SASL requires TLS); supports {{Variables}}"),
                F("sasl_username", "SASL Username", "text", false, "", "SASL username; supports {{Variables}} (redacted in errors)"),
                F("sasl_password", "SASL Password", "text", false, "", "SASL password; supply secrets via registry variables such as {{KAFKA_PASSWORD}} rather than committing them to XML")
            ]),
        C("http_client", "HTTP / REST Client", "Integration & Web", "flow",
            "Executes HTTP GET/POST/PUT/DELETE requests with headers, TLS/proxy controls, and response variable capture.",
            true, "Request body content (for POST/PUT). Supports JSON and variable interpolation.",
            WithRetryPolicy(
            [
                F("id", "Step ID", "text", true, "", "Unique step ID for logging and orchestration"),
                F("uri", "Endpoint URI", "text", true, "", "Target endpoint URI (supports {{Variables}} & query params)"),
                F("url", "Endpoint URL (Alias)", "text", false, "", "Optional alias for uri"),
                F("method", "HTTP Method", "select", true, "GET", "HTTP request verb", ["GET", "POST", "PUT", "DELETE", "PATCH", "HEAD", "OPTIONS"]),
                F("headers", "Request Headers", "text", false, "", "Custom headers: Header: Value, Header2: Value2"),
                F("content_type", "Content-Type", "text", false, "", "Shortcut for Content-Type header (e.g. application/json, text/xml)"),
                F("data", "Request Data", "text", false, "", "Optional inline payload attribute (overrides body)"),
                F("output_variable", "Response Variable", "text", false, "", "Variable name receiving the response body text"),
                F("status_code_var", "Status Code Variable", "text", false, "", "Variable name receiving integer HTTP status code (e.g. 200, 404)"),
                F("timeout", "Timeout Duration", "text", false, "", "Total request timeout duration (e.g. 10s, 30s, 2m)"),
                F("proxy", "HTTP Proxy URL", "text", false, "", "Proxy URL (e.g. http://proxy.internal:8080)"),
                F("tls_insecure_skip_verify", "Skip TLS Verify", "select", false, "false", "Disable SSL/TLS certificate validation checks", ["false", "true"]),
                F("follow_redirects", "Follow Redirects", "select", false, "true", "Follow HTTP 3xx redirect responses automatically", ["true", "false"]),
                F("description", "Description", "text", false, "", "Step explanation displayed in logs and flowcharts")
            ]))
    ];
}
