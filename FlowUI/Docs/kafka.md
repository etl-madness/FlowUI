# Kafka node

`<kafka>` reads a bounded batch from a Kafka topic into a variable or a
database, or writes messages from a variable or database query to a topic.
The node uses consumer groups and an idempotent producer.

## Configuration

`operation` (`read` or `write`), `brokers` (comma-separated `host:port`
addresses), and `topic` are required. The optional `id` is generated when
omitted.

For reads, specify a consumer `group` and exactly one destination:
`output_variable`, or `db` and `target_table`. The table must already exist.
`start_offset` is `earliest` (default) or `latest` when no committed offset
exists or it is out of range. Reads do not accept `input_variable` or a query.

For writes, specify exactly one source: `input_variable`, or `db` and a SELECT
query in the element body. Do not supply read destinations or consumer options.
The query must return columns named `key`, `value`, `headers`, and `timestamp`.
Keys and values are nullable binary or text; headers are a nullable JSON
header array; timestamp is nullable RFC 3339 text or a database time value.
Use read-only database credentials: SELECT statements can invoke functions
with side effects.

`timeout` defaults to `30s`; a poll that times out is an error. `max_messages`
defaults to 100 and has a maximum of 10,000. `max_message_bytes` defaults to
1 MiB; `max_batch_bytes` defaults to 4 MiB and has a maximum of 64 MiB.
The per-message byte limit must not exceed the batch byte limit. Sizes include key, value,
and header bytes plus an allowance per message and header. Compressed Kafka
batches may temporarily buffer more than the configured batch size; oversized
decoded messages or batches are rejected without committing offsets.

### TLS and SASL

Set `tls="true"` to enable certificate-verified TLS. `tls_ca_file` adds a PEM
CA bundle to system roots. Supply `tls_cert_file` and `tls_key_file` together
for client authentication; `tls_server_name` overrides the server name.
TLS file paths are confined to the configured Flow working directory.

`sasl_mechanism` accepts `PLAIN`, `SCRAM-SHA-256`, or `SCRAM-SHA-512` and
requires TLS. Supply `sasl_username` and `sasl_password`. Broker, topic, group,
table, TLS file, server-name, and SASL string attributes support
`{{VariableName}}` interpolation. Supply secrets via the registry rather
than committing them to XML.

## Message format

Variable input and output are JSON arrays of envelopes:

```json
[
  {
    "topic": "events",
    "partition": 0,
    "offset": 42,
    "timestamp": "2026-12-11T12:00:00Z",
    "key": "a2V5",
    "value": "aGVsbG8=",
    "headers": [{"key": "source", "value": "Zmxvdw=="}]
  }
]
```

Keys, values, and header values are base64-encoded bytes. JSON `null` and an
empty byte string (`""`) are distinct. Headers are an ordered array, so
duplicate names are preserved. Timestamps use RFC 3339. On write, the
configured topic is used; envelope topic, partition, and offset do not direct
the producer. Each input message must explicitly include `value`; use `null`
to publish a tombstone.

## Examples

Read to a variable and publish that batch:

```xml
<pipeline name="kafka_variable">
  <flow>
    <kafka id="read_events" operation="read"
           brokers="{{KAFKA_BROKERS}}" topic="events"
           group="flow-consumer" start_offset="earliest"
           output_variable="EVENTS" timeout="30s" />
    <kafka id="write_events" operation="write"
           brokers="{{KAFKA_BROKERS}}" topic="events-copy"
           input_variable="EVENTS" />
  </flow>
</pipeline>
```

Read to a pre-existing SQLite table (use equivalent types for other SQL
drivers):

```sql
CREATE TABLE kafka_events (
  "topic" TEXT NOT NULL, "partition" INTEGER NOT NULL,
  "offset" INTEGER NOT NULL, "timestamp" TEXT NOT NULL,
  "key" BLOB, "value" BLOB, "headers" TEXT NOT NULL,
  UNIQUE ("topic", "partition", "offset")
);
```

```xml
<pipeline name="kafka_database">
  <flow>
    <kafka id="load_events" operation="read" brokers="{{KAFKA_BROKERS}}"
           topic="events" group="flow-loader" db="app_db"
           target_table="kafka_events" />
    <kafka id="publish_events" operation="write" brokers="{{KAFKA_BROKERS}}"
           topic="events-copy" db="app_db">
      SELECT "key", "value", "headers", "timestamp" FROM kafka_events
    </kafka>
  </flow>
</pipeline>
```

Database output inserts one row per message with parameterized SQL; `headers`
contains the JSON header array. A unique constraint detects duplicates but does
not automatically ignore them. Register `app_db` before running the example.

## Delivery and transactions

Consumer auto-commit is disabled. Variable output is stored before offsets are
committed; a subsequent pipeline failure can lose downstream processing because
the variable is not durable. A failed multi-partition commit may already have
committed some partitions.

Database output commits offsets after its database transaction commits. Inside
a transaction group on the same database, offset commit is deferred until the
outermost commit; rollback closes the consumer without committing offsets.
Kafka and SQL do not share an atomic transaction: a crash, rebalance, or commit
failure after SQL commit can cause redelivery. A long-running transaction can
exceed the consumer group rebalance timeout. Use an idempotent database
strategy where duplicates matter, and avoid multiple reads with the same group
in one transaction because the first can block the next group join.

The producer waits for all in-sync replicas and enables idempotence for
client-level retries. Failed or ambiguous acknowledgments fail the node, but
application-level retries can duplicate messages and a failed batch may have
partially succeeded. Publishing inside a database transaction cannot be rolled
back. Ordering is guaranteed only within a partition. On success, the message
count is stored in `LAST_OUTPUT`; variable reads also store their JSON output
there.
