# Overview of the `<template>` and `<template_html>` Nodes in Flow

The `<template>` and `<template_html>` nodes in `flow` allow you to dynamically generate text, configuration files, emails, or payloads by leveraging Go's powerful `text/template` engine. The `<template>` node uses the `text/template` engine, while the `<template_html>` node uses the `html/template` engine, which provides automatic HTML escaping to help prevent XSS vulnerabilities. They evaluate your current pipeline variables and render them into the desired output format, which can then be saved to a variable for use in subsequent pipeline steps.

## Key Attributes
* **`id`**: Unique identifier for the template node.
* **`name`**: (Optional) Name of the template being parsed.
* **`file`**: (Optional) Path to an external template file. If omitted, the node uses inline text.
* **`output_variable`** (or **`output_variable`**): The variable where the rendered text will be stored.

---

## Examples

### 1. Simple Inline Template
Use the template element to quickly generate text using pipeline variables.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="USER_NAME" type="string" value="Alice" />
        <variable name="ROLE" type="string" value="Admin" />
    </variables>
    <flow>
        <template id="welcome_msg" output_variable="EMAIL_BODY">
            Hello {{.USER_NAME}}, 
            Welcome back! Your current role is: {{.ROLE}}.
        </template>
        <script lang="bash">
            echo "$EMAIL_BODY"
        </script>
    </flow>
</pipeline>
```

### 2. Loading an External Template File
For larger templates (like HTML emails or complex configurations), you can point the node to an external file.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="REPORT_DATE" type="string" value="2026-08-25" />
        <variable name="TOTAL_SALES" type="float" value="15430.50" />
    </variables>
    <flow>
        <template id="gen_report" file="templates/monthly_report.tmpl" output_variable="HTML_REPORT" />
    </flow>
</pipeline>
```

### 3. Conditional Rendering
Because it uses Go's `text/template`, you can use native template logic like `if/else` directly inside the template.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="IS_PREMIUM" type="bool" value="true" />
        <variable name="USER" type="string" value="Bob" />
    </variables>
    <flow>
        <template id="promo_msg" output_variable="PROMO_TEXT">
            Hi {{.USER}},
            {{if .IS_PREMIUM}}
            Thank you for being a premium subscriber! Here is your 20% discount code.
            {{else}}
            Upgrade to premium today to get exclusive discounts!
            {{end}}
        </template>
    </flow>
</pipeline>
```

### 4. Generating a JSON Payload for HTTP POST
A great use case for templates is cleanly generating JSON bodies for subsequent `<sql_bulk>` calls.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="ORDER_ID" type="int" value="9924" />
        <variable name="STATUS" type="string" value="SHIPPED" />
    </variables>
    <flow>
        <template id="build_json" output_variable="REQ_BODY">
            {
                "order_id": {{.ORDER_ID}},
                "status": "{{.STATUS}}",
                "timestamp": "2026-08-25T18:00:00Z"
            }
        </template>
        
        <sql_bulk method="POST" uri="https://api.example.com/webhook" content_type="application/json" data="{{REQ_BODY}}" />
    </flow>
</pipeline>
```

### 5. Dynamic SQL Query Generation
You can render complex SQL statements and pass them into SQL scripts or stream ETL steps.

```xml
<pipeline xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
          xsi:noNamespaceSchemaLocation="https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd">
    <variables>
        <variable name="TARGET_TABLE" type="string" value="sales_q3" />
        <variable name="MIN_AMOUNT" type="int" value="1000" />
    </variables>
    <flow>
        <template id="build_sql" output_variable="DYNAMIC_SQL">
            SELECT id, amount, customer_id 
            FROM dbo.raw_sales 
            WHERE amount > {{.MIN_AMOUNT}}
            INTO {{.TARGET_TABLE}};
        </template>
        
        <!-- Execute SQL from variable -->
        <sql db="analytics" input_variable="DYNAMIC_SQL" />
    </flow>
</pipeline>
```

### 6. Streaming Database Rows to Template and Standard Output (`os.stdio`)
For a comprehensive guide and runnable example demonstrating database streaming row iteration, Go template formatting, and direct printing to `os.Stdout` (`os.stdio`), see:
* Guide: [`docs/db_select_template_stdio.md`](db_select_template_stdio.md)
* Example Pipeline: [`examples/db_select_template_stdio.xml`](../examples/db_select_template_stdio.xml)

