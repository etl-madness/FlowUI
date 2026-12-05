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

    private static List<string> ValidateAgainstPipelineXsd(string xml)
    {
        var errors = new List<string>();
        var schemaSet = new XmlSchemaSet();
        using (var xsdReader = XmlReader.Create(ResolvePipelineXsdPath()))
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

    [Fact]
    public void CatalogService_UsesCanonicalV150VariableAttributes_AcrossAll31Components()
    {
        var catalog = new CatalogService();
        Assert.Equal(31, catalog.Components.Count);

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
            Description = "Validates all 31 Flow v1.5.0 components against pipeline.xsd"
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

            var content = meta.HasContent
                ? meta.Type switch
                {
                    "template_html" or "html_template" => "<h1>Report {{.Title}}</h1>",
                    "yarn_job" => "{\"application-type\":\"MAPREDUCE\"}",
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

    [Fact]
    public void DocsService_LoadsHadoopAndLockGuides_AndProductVersionIsV150()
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
        Assert.Equal("v1.5.0", productInfo.Version);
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
