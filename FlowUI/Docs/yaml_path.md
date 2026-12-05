# Overview of the `<yaml_path>` Node in Flow

The `<yaml_path>` node in `flow` enables evaluating path queries against raw YAML content loaded from disk files or stored inside pipeline variables. It converts YAML structures into normalized JSON in memory and evaluates path expressions, writing the output back to downstream pipeline variables.

## Key Attributes

* **`file`**: (Optional) Path to a `.yaml` or `.yml` file on disk. Supports `{{VarName}}` variable interpolation.
* **`input_variable`**: (Optional) Pipeline environment variable containing raw YAML text.
* **`path` / `yamlpath`**: (Optional) The path query expression to evaluate. Alternatively, the path expression can be written inside the element body.
* **`mode`**: (Optional) Format of the extracted output:
  * `value` (Default): Returns scalar text or line-separated value matches.
  * `json`: Returns extracted sub-objects as a formatted JSON string.
  * `json_array`: Serializes all matched nodes into a JSON array string.
  * `yaml`: Serializes matched nodes back into clean YAML block format.
* **`output_variable`**: Target pipeline environment variable where extracted results will be saved.

---

## Examples

### 1. Extracting a Database Host from a Configuration File
Load a service configuration file and extract a scalar database connection string.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="CONFIG_FILE" type="string" value="./config/app.yaml" />
    </variables>

    <flow>
        <!-- Extract the database host string into variable DB_HOST -->
        <yaml_path 
            file="{{CONFIG_FILE}}" 
            path="$.database.connection.host" 
            output_variable="DB_HOST" />

        <script lang="bash">
            echo "Connecting to database at: $DB_HOST"
        </script>
    </flow>
</pipeline>
```

### 2. Extracting Nested Objects as JSON (mode="json")
Extract a sub-map or configuration block from a YAML file directly into a JSON string to pass into an HTTP client node.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <flow>
        <!-- Extract the entire telemetry configuration block as JSON -->
        <yaml_path 
            file="./config/services.yaml" 
            path="$.telemetry.metrics" 
            mode="json" 
            output_variable="METRICS_CONFIG_JSON" />

        <sql_bulk 
            method="POST" 
            uri="[https://api.example.com/v1/config](https://api.example.com/v1/config)" 
            content_type="application/json" 
            data="{{METRICS_CONFIG_JSON}}" />
    </flow>
</pipeline>
```

### 3. Multi-Line Body Expression with Variable Interpolation
Place dynamic or complex path queries directly inside the element body using template variable substitution.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="ENVIRONMENT" type="string" value="production" />
    </variables>

    <flow>
        <file_read file="./config/deployments.yaml" output_variable="MANIFEST_YAML" />

        <!-- Filter deployment settings based on pipeline environment -->
        <yaml_path input_variable="MANIFEST_YAML" output_variable="ACTIVE_REPLICAS">
            $.environments[?(@.name == '{{ENVIRONMENT}}')].replicaCount
        </yaml_path>
    </flow>
</pipeline>
```

### 4. Extracting Kubernetes Container Images (mode="json_array")
Extract a list of container images from a Kubernetes manifest file as a clean JSON array string.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <flow>
        <!-- Query all container images across all specs -->
        <yaml_path 
            file="./k8s/deployment.yaml" 
            mode="json_array" 
            output_variable="CONTAINER_IMAGES">
            $.spec.template.spec.containers[*].image
        </yaml_path>

        <script lang="bash">
            echo "Deployed Images Array: $CONTAINER_IMAGES"
        </script>
    </flow>
</pipeline>
```

### 5. Re-serializing Matched Nodes to YAML (mode="yaml")
Extract a sub-section of a larger YAML document and output it formatted as valid YAML for writing to disk.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <flow>
        <file_read file="./config/cluster.yaml" output_variable="FULL_CLUSTER_YAML" />

        <!-- Extract storage spec back out as pure YAML -->
        <yaml_path 
            input_variable="FULL_CLUSTER_YAML" 
            path="$.cluster.storage" 
            mode="yaml" 
            output_variable="STORAGE_YAML" />

        <!-- Write the isolated storage configuration to a new file -->
        <file_save file="./output/storage_spec.yaml" input_variable="STORAGE_YAML" />
    </flow>
</pipeline>
```