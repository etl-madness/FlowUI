# Distributed Lock Container Guide (`<lock>`)

The `<lock>` container node provides distributed mutual exclusion around a block of nested pipeline steps. Before executing any child nodes, Flow acquires a named lock in the configured database or key-value store, and automatically releases it when the block exits (whether on success, error, or cancellation).

---

## Supported Lock Backends

| Driver (`<database driver="...">`) | Locking Mechanism | Notes |
| :--- | :--- | :--- |
| **`redis` / `valkey`** | `SET key token NX PX <ttl>` + atomic Lua compare-and-delete | Distributed lease lock with automatic TTL expiry. |
| **`etcd`** | `concurrency.NewSession` + `concurrency.NewMutex` | Lease-backed distributed mutex across etcd clusters. |
| **`postgres`** | `pg_try_advisory_lock` / `pg_advisory_unlock` | Session-scoped PostgreSQL advisory lock. |
| **`sqlserver` / `azuresql`** | `sp_getapplock` / `sp_releaseapplock` | Native SQL Server application lock. |
| **`mysql` / `mariadb`** | `GET_LOCK` / `RELEASE_LOCK` | Native MySQL named lock. |
| **`sqlite` / `oracle`** | Transactional lease rows in `flow_locks` | Uses the `flow_locks` table (generated via `flow -print-ddl <dialect>`). |

---

## Attribute Reference

| Attribute | Alias(es) | Required | Default | Description |
| :--- | :--- | :---: | :---: | :--- |
| `id` | `name` | No | Auto-generated | Unique identifier for the lock container. |
| `db` | `database` | **Yes** | — | Name of the configured `<database>` connection backing the lock. |
| `key` | — | **Yes** | — | Logical lock key name (supports `{{VarName}}` interpolation). |
| `timeout` | — | No | `30s` | Maximum time to wait while attempting to acquire the lock before failing. |
| `ttl` | — | No | `5m` | Lease time-to-live for distributed lock stores (`redis`, `etcd`, `flow_locks`). |
| `description` | — | No | — | Human-readable description of the lock scope. |

---

## Example: Preventing Overlapping Nightly ETL Runs

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="RUN_DATE" type="string" value="2026-12-03" />
    </variables>

    <databases>
        <database name="lock_redis" driver="redis" connection_string="redis://localhost:6379/0" />
        <database name="warehouse" driver="postgres" connection_string="postgres://etl@localhost:5432/dw?sslmode=disable" />
    </databases>

    <flow>
        <lock id="orders_load_lock" db="lock_redis" key="etl:orders:{{RUN_DATE}}" timeout="30s" ttl="10m">
            <sql id="truncate_stage" db="warehouse">
                TRUNCATE TABLE stage.orders_daily;
            </sql>
            <sql id="merge_orders" db="warehouse">
                INSERT INTO mart.orders_daily SELECT * FROM stage.orders_daily;
            </sql>
        </lock>
    </flow>
</pipeline>
```
