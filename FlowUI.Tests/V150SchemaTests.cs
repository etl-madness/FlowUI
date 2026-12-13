using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;
using FlowUI.Models;
using FlowUI.Services;
using FlowUI.Services.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

namespace FlowUI.Tests;

public class V150SchemaTests
{
    private static readonly HashSet<string> DisallowedLegacyCatalogAttrNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "output_var",
        "out_var",
        "if_var",
        "fail_var",
        "into",
        "source",
        "status_into",
        "var",
        "variable"
    };

    private static string ResolvePipelineXsdPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "FlowUI", "xsd", "pipeline.xsd");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate FlowUI/xsd/pipeline.xsd from test base directory.");
    }

    private static string ResolveOptionsXsdPath() =>
        Path.Combine(Path.GetDirectoryName(ResolvePipelineXsdPath())!, "options.xsd");

    private static List<string> ValidateAgainstXsd(string xml, string xsdPath)
    {
        var errors = new List<string>();
        var schemaSet = new XmlSchemaSet();
        using (var xsdReader = XmlReader.Create(xsdPath))
        {
            schemaSet.Add(string.Empty, xsdReader);
        }
        schemaSet.Compile();

        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = schemaSet,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings
        };
        settings.ValidationEventHandler += (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                errors.Add($"Line {e.Exception?.LineNumber}: {e.Message}");
            }
        };

        using var sr = new StringReader(xml);
        using var reader = XmlReader.Create(sr, settings);
        while (reader.Read())
        {
            // Read entire document to trigger XSD validation
        }

        return errors;
    }

    private static List<string> ValidateAgainstPipelineXsd(string xml) =>
        ValidateAgainstXsd(xml, ResolvePipelineXsdPath());

    [Fact]
    public void CatalogService_UsesCanonicalVariableAttributes_AcrossAllComponents()
    {
        var catalog = new CatalogService();
        Assert.Equal(32, catalog.Components.Count);

        foreach (var comp in catalog.Components)
        {
            foreach (var attr in comp.Attributes)
            {
                Assert.False(
                    DisallowedLegacyCatalogAttrNames.Contains(attr.Name),
                    $"Component '{comp.Type}' still exposes legacy pre-v1.5.0 attribute '{attr.Name}'.");
            }
        }
    }

    [Fact]
    public async Task SeededDefaultPipelineAndConfigDrafts_PassStrictPipelineXsdValidation()
    {
        var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.JsonResponse("""{"status":"ok"}"""));
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:8080") };
        var api = new FlowApiClient(http, NullLogger<FlowApiClient>.Instance);
        var provider = new FakeUiAuthProvider();
        var auth = new UiAuthenticationService([provider], api);
        await auth.LoginAsync("admin", "pw");

        var studio = new StudioStateService(
            api,
            auth,
            new CatalogService(),
            new XmlGeneratorService(),
            new XmlImporterService(),
            new FlowCryptoService(),
            NullLogger<StudioStateService>.Instance);

        // 1. Default Pipeline draft
        var pipeErrors = ValidateAgainstPipelineXsd(studio.GeneratedXml);
        Assert.True(pipeErrors.Count == 0, $"Default pipeline failed pipeline.xsd:\n{string.Join("\n", pipeErrors)}\nXML:\n{studio.GeneratedXml}");

        // 2. Default Config draft
        studio.SeedDefaultConfigDraft();
        var cfgErrors = ValidateAgainstPipelineXsd(studio.GeneratedXml);
        Assert.True(cfgErrors.Count == 0, $"Default config failed pipeline.xsd:\n{string.Join("\n", cfgErrors)}\nXML:\n{studio.GeneratedXml}");
    }

    [Fact]
    public void AllCatalogComponents_GenerateValidV150PipelineXml_IncludingHadoopAndLock()
    {
        var catalog = new CatalogService();
        var generator = new XmlGeneratorService();
        var importer = new XmlImporterService();

        var draft = new PipelineDraft
        {
            ArtifactType = "pipeline",
            Name = "v150_all_components",
            Description = "Validates all catalog components against pipeline.xsd"
        };

        long nextId = 1;
        PipelineNode MakeSampleNode(ComponentMeta meta)
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in meta.Attributes)
            {
                if (!string.IsNullOrEmpty(f.Default))
                {
                    attrs[f.Name] = f.Default;
                }
                else if (f.Required)
                {
                    attrs[f.Name] = f.Name switch
                    {
                        "id" => $"{meta.Type}_1",
                        "name" => $"{meta.Type}_name",
                        "value" => "sample_val",
                        "driver" => "sqlserver",
                        "connection_string" => "Server=localhost;Database=ETL;",
                        "db" => "main_db",
                        "key" => "lock:daily_etl",
                        "target_table" => "dbo.dest_table",
                        "path" => meta.Type is "json_path" or "yaml_path" ? "$.items[0]" : "./data/file.txt",
                        "xpath" => "//item/text()",
                        "file" => "./data/sheet.xlsx",
                        "remote_path" => "/warehouse/staging/orders.csv",
                        "url" or "uri" => "https://livy.corp.local:8998",
                        "method" => "GET",
                        "language" => "go",
                        "op" => "list",
                        "input_variable" => "in_var",
                        "output_variable" => "out_var",
                        _ => "sample"
                    };
                }
            }

            if (meta.Type is "json_path" or "yaml_path" or "xml_xpath" or "xml_path")
            {
                attrs["input_variable"] = "payload_var";
            }
            else if (meta.Type == "kafka")
            {
                attrs["group"] = "flow-consumer";
                attrs["output_variable"] = "events";
            }

            var content = meta.HasContent
                ? meta.Type switch
                {
                    "template_html" or "html_template" => "<h1>Report {{.Title}}</h1>",
                    "yarn_job" => "{\"application-type\":\"MAPREDUCE\"}",
                    "kafka" => "",
                    _ => "SELECT 1;"
                }
                : string.Empty;

            var node = new PipelineNode
            {
                Id = nextId++,
                Section = meta.Section,
                NodeType = meta.Type,
                Attributes = attrs,
                ContentText = content
            };

            if (meta.Type == "if")
            {
                importer.EnsureIfBranches(node, () => nextId++);
            }
            else if (meta.Type == "lock")
            {
                node.Children.Add(new PipelineNode
                {
                    Id = nextId++,
                    ParentNodeId = node.Id,
                    Section = "flow",
                    NodeType = "sql",
                    Attributes = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["id"] = "locked_sql",
                        ["db"] = "main_db",
                        ["output_variable"] = "locked_rows"
                    },
                    ContentText = "SELECT 1;"
                });
            }

            return node;
        }

        foreach (var comp in catalog.Components)
        {
            if (comp.Type == "preflight")
            {
                continue; // <preflight> is rendered as the top-level section wrapper
            }

            var node = MakeSampleNode(comp);
            switch (comp.Section)
            {
                case "variables":
                    draft.VariableNodes.Add(node);
                    break;
                case "databases":
                    draft.DatabaseNodes.Add(node);
                    break;
                case "preflight":
                    draft.PreflightNodes.Add(node);
                    break;
                default:
                    draft.FlowNodes.Add(node);
                    break;
            }
        }

        var xml = generator.GeneratePipelineXml(draft);
        Assert.DoesNotContain("<xml_path ", xml);
        Assert.Contains("<xml_xpath ", xml);
        Assert.Contains("<lock ", xml);
        Assert.Contains("<hdfs ", xml);
        Assert.Contains("<hadoop_job ", xml);
        Assert.Contains("<livy ", xml);
        Assert.Contains("<yarn_job ", xml);
        Assert.Contains("<kafka ", xml);

        var xsdErrors = ValidateAgainstPipelineXsd(xml);
        Assert.True(xsdErrors.Count == 0, $"Generated XML failed pipeline.xsd validation:\n{string.Join("\n", xsdErrors)}\nXML:\n{xml}");

        // Round-trip import and verify <lock> children are preserved
        var reimported = importer.ImportFromXml(xml);
        var lockNode = reimported.FlowNodes.FirstOrDefault(n => n.NodeType == "lock");
        Assert.NotNull(lockNode);
        Assert.Single(lockNode.Children);
        Assert.Equal("locked_sql", lockNode.Children[0].Attributes["id"]);
    }

    [Theory]
    [InlineData("""<pipeline name="bad1"><flow><file_read id="r1" path="a.txt" into="v1" /></flow></pipeline>""")]
    [InlineData("""<pipeline name="bad2"><flow><sql id="q1" db="d1" output_var="v1">SELECT 1;</sql></flow></pipeline>""")]
    [InlineData("""<pipeline name="bad3"><preflight><assert id="a1" var="env" equals="prod" fail_var="err" /></preflight></pipeline>""")]
    public void PipelineXsd_RejectsLegacyPreV150VariableAttributes(string legacyXml)
    {
        var errors = ValidateAgainstPipelineXsd(legacyXml);
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData("<preflight>{0}</preflight>")]
    [InlineData("<flow>{0}</flow>")]
    [InlineData("<flow><group>{0}</group></flow>")]
    [InlineData("<flow><if><then>{0}</then><else>{0}</else></if></flow>")]
    [InlineData("<flow><if>{0}</if></flow>")]
    [InlineData("<flow><foreach>{0}</foreach></flow>")]
    public void PipelineXsd_AcceptsKafkaInNodeContainers(string container)
    {
        const string kafka = """<kafka operation="write" brokers="localhost:9092" topic="events" db="source" tls="true" max_messages="2">SELECT "value" FROM events</kafka>""";
        var xml = $"""<pipeline name="kafka">{string.Format(container, kafka)}</pipeline>""";
        Assert.Empty(ValidateAgainstPipelineXsd(xml));
    }

    [Theory]
    [InlineData("http://www.w3.org/2001/XMLSchema-instance", "http://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd")]
    [InlineData("http://www.w3.org/2001/XMLSchema-instance", "https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd")]
    [InlineData("https://www.w3.org/2001/XMLSchema-instance", "http://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd")]
    [InlineData("https://www.w3.org/2001/XMLSchema-instance", "https://raw.githubusercontent.com/etl-madness/flow/main/xsd/pipeline.xsd")]
    public void PipelineXsd_AcceptsHttpAndHttpsXsiAndNoNamespaceSchemaLocation(string xsiNs, string schemaLoc)
    {
        var xml = $"""<pipeline xmlns:xsi="{xsiNs}" xsi:noNamespaceSchemaLocation="{schemaLoc}" name="xsi_test"><flow /></pipeline>""";
        Assert.Empty(ValidateAgainstPipelineXsd(xml));
    }

    [Theory]
    [InlineData("http://www.w3.org/2001/XMLSchema-instance", "http://raw.githubusercontent.com/etl-madness/go-flow/main/xsd/options.xsd")]
    [InlineData("http://www.w3.org/2001/XMLSchema-instance", "https://raw.githubusercontent.com/etl-madness/go-flow/main/xsd/options.xsd")]
    [InlineData("https://www.w3.org/2001/XMLSchema-instance", "http://raw.githubusercontent.com/etl-madness/go-flow/main/xsd/options.xsd")]
    [InlineData("https://www.w3.org/2001/XMLSchema-instance", "https://raw.githubusercontent.com/etl-madness/go-flow/main/xsd/options.xsd")]
    public void OptionsXsd_AcceptsHttpAndHttpsXsiAndNoNamespaceSchemaLocation(string xsiNs, string schemaLoc)
    {
        var xml = $"""<flow_cli_options xmlns:xsi="{xsiNs}" xsi:noNamespaceSchemaLocation="{schemaLoc}"><options><format>stream</format></options></flow_cli_options>""";
        Assert.Empty(ValidateAgainstXsd(xml, ResolveOptionsXsdPath()));
        Assert.NotEmpty(ValidateAgainstXsd("""<flow_cli_options bogus="1"><options><format>stream</format></options></flow_cli_options>""", ResolveOptionsXsdPath()));
    }

    [Theory]
    [InlineData("""<kafka brokers="localhost:9092" topic="events" />""")]
    [InlineData("""<kafka operation="read" topic="events" />""")]
    [InlineData("""<kafka operation="read" brokers="localhost:9092" />""")]
    [InlineData("""<kafka operation="read" brokers="localhost:9092" topic="events" max_messages="-1" />""")]
    [InlineData("""<kafka operation="read" brokers="localhost:9092" topic="events" tls="sometimes" />""")]
    [InlineData("""<kafka operation="read" brokers="localhost:9092" topic="events" commit_offsets="sometimes" />""")]
    [InlineData("""<kafka operation="read" brokers="localhost:9092" topic="events" unknown="x" />""")]
    public void PipelineXsd_RejectsInvalidKafkaAttributes(string kafka)
    {
        Assert.NotEmpty(ValidateAgainstPipelineXsd($"""<pipeline name="kafka"><flow>{kafka}</flow></pipeline>"""));
    }

    [Fact]
    public void KafkaCatalogAttributes_MatchSchema_AndSqlRoundTrips()
    {
        var schemaSet = new XmlSchemaSet();
        schemaSet.Add(string.Empty, ResolvePipelineXsdPath());
        schemaSet.Compile();
        var kafkaType = (XmlSchemaComplexType)schemaSet.GlobalTypes[new XmlQualifiedName("KafkaType")]!;
        var schemaAttributes = kafkaType.AttributeUses.Values.Cast<XmlSchemaAttribute>()
            .Select(a => a.Name!).OrderBy(n => n).ToArray();
        var kafka = new CatalogService().GetByType("kafka")!;
        Assert.Equal(schemaAttributes, kafka.Attributes.Select(a => a.Name).OrderBy(n => n).ToArray());

        const string xml = """<pipeline name="kafka"><flow><kafka operation="write" brokers="localhost:9092" topic="events" db="source">SELECT "key", "value", "headers", "timestamp" FROM events</kafka></flow></pipeline>""";
        var importer = new XmlImporterService();
        var generated = new XmlGeneratorService().GeneratePipelineXml(importer.ImportFromXml(xml));
        Assert.Empty(ValidateAgainstPipelineXsd(generated));
        var node = Assert.Single(importer.ImportFromXml(generated).FlowNodes);
        Assert.Equal("kafka", node.NodeType);
        Assert.Equal("source", node.Attributes["db"]);
        Assert.Equal("""SELECT "key", "value", "headers", "timestamp" FROM events""", node.ContentText.Trim());

        const string peekXml = """<pipeline name="kafka_peek"><flow><kafka id="peek" operation="read" brokers="localhost:9092" topic="events" start_offset="earliest" commit_offsets="false" idle_timeout="2s" output_variable="PEEKED" /></flow></pipeline>""";
        var peekGenerated = new XmlGeneratorService().GeneratePipelineXml(importer.ImportFromXml(peekXml));
        Assert.Empty(ValidateAgainstPipelineXsd(peekGenerated));
        var peekNode = Assert.Single(importer.ImportFromXml(peekGenerated).FlowNodes);
        Assert.Equal("false", peekNode.Attributes["commit_offsets"]);
        Assert.Equal("2s", peekNode.Attributes["idle_timeout"]);
    }

    [Fact]
    public void KafkaHandbookExamples_ValidateAgainstPipelineXsd()
    {
        var docs = new DocsService(new CatalogService(), new FakeDocsEnv());
        var blocks = Regex.Matches(docs.GetComponentGuideMarkdown("kafka"), @"```xml\s*([\s\S]*?)```");
        Assert.NotEmpty(blocks);
        foreach (Match block in blocks)
        {
            var xml = block.Groups[1].Value.Trim();
            var errors = ValidateAgainstPipelineXsd(xml);
            Assert.True(errors.Count == 0, $"Kafka handbook example failed pipeline.xsd:\n{string.Join("\n", errors)}\nXML:\n{xml}");
        }
    }

    [Fact]
    public void DocsService_LoadsHadoopAndLockGuides_AndProductVersionIsV154()
    {
        var catalog = new CatalogService();
        var docs = new DocsService(catalog, new FakeDocsEnv());

        var hadoopMd = docs.GetComponentGuideMarkdown("hadoop");
        Assert.Contains("Hadoop Ecosystem Guide", hadoopMd);
        Assert.Equal(hadoopMd, docs.GetComponentGuideMarkdown("hdfs"));

        var livyMd = docs.GetComponentGuideMarkdown("hadoop_job");
        Assert.Contains("hadoop_job", livyMd, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(livyMd, docs.GetComponentGuideMarkdown("livy"));

        var yarnMd = docs.GetComponentGuideMarkdown("yarn_job");
        Assert.Contains("yarn_job", yarnMd, StringComparison.OrdinalIgnoreCase);

        var lockMd = docs.GetComponentGuideMarkdown("lock");
        Assert.Contains("<lock", lockMd, StringComparison.OrdinalIgnoreCase);

        var luaMd = docs.GetComponentGuideMarkdown("lua");
        Assert.Contains("Lua", luaMd, StringComparison.OrdinalIgnoreCase);

        var dbMd = docs.GetComponentGuideMarkdown("database");
        Assert.Contains("`hdfs`", dbMd);
        Assert.Contains("`webhdfs`", dbMd);
        Assert.Contains("`hive`", dbMd);
        Assert.Contains("`impala`", dbMd);
        Assert.Contains("`sparksql`", dbMd);
        Assert.Contains("`trino`", dbMd);
        Assert.Contains("`<hdfs>`", dbMd);
        Assert.Contains("`stage_store`", dbMd);
        Assert.Contains("`<lock", dbMd);
        Assert.Contains("`hadoop`", dbMd);

        var xmlBlocks = Regex.Matches(dbMd, @"```xml\s*([\s\S]*?)```");
        Assert.True(xmlBlocks.Count >= 14, $"Expected at least 14 XML examples in database.md, found {xmlBlocks.Count}.");
        var blockIndex = 0;
        foreach (Match block in xmlBlocks)
        {
            blockIndex++;
            var snippet = block.Groups[1].Value.Trim();
            var xsdErrors = ValidateAgainstPipelineXsd(snippet);
            Assert.True(xsdErrors.Count == 0, $"database.md XML block #{blockIndex} failed pipeline.xsd:\n{string.Join("\n", xsdErrors)}\nXML:\n{snippet}");
        }

        var productInfo = new ProductInfoService();
        Assert.Equal("v1.5.5", productInfo.Version);
        Assert.Contains("Flow API version v1.5.4", productInfo.Description);
    }

    private sealed class FakeDocsEnv : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "FlowUI";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
