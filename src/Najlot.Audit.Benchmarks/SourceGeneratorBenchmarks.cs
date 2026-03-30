using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Najlot.Audit.SourceGenerator;
using System.Collections.Immutable;
using System.Text;

namespace Najlot.Audit.Benchmarks;

[MemoryDiagnoser]
[Config(typeof(BenchmarksConfig))]
public class SourceGeneratorBenchmarks
{
	private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
	private static readonly ImmutableArray<MetadataReference> MetadataReferences = CreateMetadataReferences();

	private GeneratorBenchmarkScenario scenario = null!;
	private GeneratorDriver providerDriver = null!;
	private GeneratorDriver registrationDriver = null!;
	private GeneratorDriver combinedDriver = null!;

	[Params(10, 50)]
	public int ProviderCount { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		scenario = GeneratorBenchmarkScenario.Create(ProviderCount, ParseOptions, MetadataReferences);
	}

	[IterationSetup(Target = nameof(ProviderIncrementalEditLatency))]
	public void SetupProviderDriver()
	{
		providerDriver = CreateProviderDriver()
			.RunGeneratorsAndUpdateCompilation(scenario.OriginalCompilation, out _, out var diagnostics);

		EnsureNoDiagnostics(diagnostics);
	}

	[IterationSetup(Target = nameof(RegistrationIncrementalEditLatency))]
	public void SetupRegistrationDriver()
	{
		registrationDriver = CreateRegistrationDriver()
			.RunGeneratorsAndUpdateCompilation(scenario.OriginalCompilation, out _, out var diagnostics);

		EnsureNoDiagnostics(diagnostics);
	}

	[IterationSetup(Target = nameof(CombinedIncrementalEditLatency))]
	public void SetupCombinedDriver()
	{
		combinedDriver = CreateCombinedDriver()
			.RunGeneratorsAndUpdateCompilation(scenario.OriginalCompilation, out _, out var diagnostics);

		EnsureNoDiagnostics(diagnostics);
	}

	[Benchmark(Description = "Provider generator full throughput")]
	public int ProviderFullGenerationThroughput()
	{
		return RunDriver(CreateProviderDriver(), scenario.OriginalCompilation);
	}

	[Benchmark(Description = "Provider generator incremental latency")]
	public int ProviderIncrementalEditLatency()
	{
		return RunDriver(providerDriver, scenario.EditedCompilation);
	}

	[Benchmark(Description = "Registration generator full throughput")]
	public int RegistrationFullGenerationThroughput()
	{
		return RunDriver(CreateRegistrationDriver(), scenario.OriginalCompilation);
	}

	[Benchmark(Description = "Registration generator incremental latency")]
	public int RegistrationIncrementalEditLatency()
	{
		return RunDriver(registrationDriver, scenario.EditedCompilation);
	}

	[Benchmark(Description = "Combined generators full throughput")]
	public int CombinedFullGenerationThroughput()
	{
		return RunDriver(CreateCombinedDriver(), scenario.OriginalCompilation);
	}

	[Benchmark(Description = "Combined generators incremental latency")]
	public int CombinedIncrementalEditLatency()
	{
		return RunDriver(combinedDriver, scenario.EditedCompilation);
	}

	private static int RunDriver(GeneratorDriver driver, CSharpCompilation compilation)
	{
		driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);
		EnsureNoDiagnostics(diagnostics);
		return outputCompilation.SyntaxTrees.Count() - compilation.SyntaxTrees.Count();
	}

	private static GeneratorDriver CreateProviderDriver()
	{
		return CSharpGeneratorDriver.Create(
			new ISourceGenerator[]
			{
				new AuditProviderGenerator().AsSourceGenerator()
			},
			parseOptions: ParseOptions);
	}

	private static GeneratorDriver CreateRegistrationDriver()
	{
		return CSharpGeneratorDriver.Create(
			new ISourceGenerator[]
			{
				new AuditRegistrationGenerator().AsSourceGenerator()
			},
			parseOptions: ParseOptions);
	}

	private static GeneratorDriver CreateCombinedDriver()
	{
		return CSharpGeneratorDriver.Create(
			new ISourceGenerator[]
			{
				new AuditProviderGenerator().AsSourceGenerator(),
				new AuditRegistrationGenerator().AsSourceGenerator()
			},
			parseOptions: ParseOptions);
	}

	private static ImmutableArray<MetadataReference> CreateMetadataReferences()
	{
		var references = new List<MetadataReference>();
		var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string trustedAssemblies)
		{
			foreach (var assemblyPath in trustedAssemblies.Split(Path.PathSeparator))
			{
				AddReference(references, seenPaths, assemblyPath);
			}
		}

		AddReference(references, seenPaths, typeof(object).Assembly.Location);
		AddReference(references, seenPaths, typeof(Audit).Assembly.Location);

		return references.ToImmutableArray();
	}

	private static void AddReference(ICollection<MetadataReference> references, ISet<string> seenPaths, string assemblyPath)
	{
		if (string.IsNullOrWhiteSpace(assemblyPath) || !seenPaths.Add(assemblyPath))
		{
			return;
		}

		references.Add(MetadataReference.CreateFromFile(assemblyPath));
	}

	private static void EnsureNoDiagnostics(ImmutableArray<Diagnostic> diagnostics)
	{
		var relevantDiagnostics = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
		if (relevantDiagnostics.Length == 0)
		{
			return;
		}

		throw new InvalidOperationException(string.Join(Environment.NewLine, relevantDiagnostics.Select(diagnostic => diagnostic.ToString())));
	}

	private sealed class GeneratorBenchmarkScenario
	{
		private GeneratorBenchmarkScenario(CSharpCompilation originalCompilation, CSharpCompilation editedCompilation)
		{
			OriginalCompilation = originalCompilation;
			EditedCompilation = editedCompilation;
		}

		public CSharpCompilation OriginalCompilation { get; }
		public CSharpCompilation EditedCompilation { get; }

		public static GeneratorBenchmarkScenario Create(
			int providerCount,
			CSharpParseOptions parseOptions,
			ImmutableArray<MetadataReference> metadataReferences)
		{
			var syntaxTrees = new List<SyntaxTree>(providerCount);
			SyntaxTree? originalEditedTree = null;
			SyntaxTree? updatedEditedTree = null;

			for (var index = 0; index < providerCount; index++)
			{
				var source = CreateProviderSource(index, edited: false);
				var tree = CSharpSyntaxTree.ParseText(source, parseOptions, path: $"AuditProvider{index}.cs");
				syntaxTrees.Add(tree);

				if (index == 0)
				{
					originalEditedTree = tree;
					updatedEditedTree = CSharpSyntaxTree.ParseText(CreateProviderSource(index, edited: true), parseOptions, path: $"AuditProvider{index}.cs");
				}
			}

			var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
			var originalCompilation = CSharpCompilation.Create(
				assemblyName: "Najlot.Audit.SourceGenerator.BenchmarkScenario",
				syntaxTrees: syntaxTrees,
				references: metadataReferences,
				options: compilationOptions);

			var editedCompilation = originalCompilation.ReplaceSyntaxTree(originalEditedTree!, updatedEditedTree!);
			return new GeneratorBenchmarkScenario(originalCompilation, editedCompilation);
		}

		private static string CreateProviderSource(int index, bool edited)
		{
			var descriptionProperty = edited ? "Summary" : "Description";
			var syntheticPath = edited ? "HasDescription" : "HasSummary";
			var builder = new StringBuilder();
			builder.AppendLine("using System;");
			builder.AppendLine("using System.Collections.Generic;");
			builder.AppendLine("using Najlot.Audit;");
			builder.AppendLine("using Najlot.Audit.Attributes;");
			builder.AppendLine();
			builder.AppendLine("namespace GeneratorBenchmark;");
			builder.AppendLine();
			builder.AppendLine($"public sealed class AuditMeta{index}");
			builder.AppendLine("{");
			builder.AppendLine("    public DateTime CreatedAt { get; set; }");
			builder.AppendLine("    public DateTime? ChangedAt { get; set; }");
			builder.AppendLine("}");
			builder.AppendLine();
			builder.AppendLine($"public sealed class AuditItem{index}");
			builder.AppendLine("{");
			builder.AppendLine("    public int Id { get; set; }");
			builder.AppendLine("    public string Name { get; set; } = string.Empty;");
			builder.AppendLine("    public bool IsDone { get; set; }");
			builder.AppendLine("}");
			builder.AppendLine();
			builder.AppendLine($"public sealed class AuditEntity{index}");
			builder.AppendLine("{");
			builder.AppendLine("    public Guid Id { get; set; }");
			builder.AppendLine("    public string Name { get; set; } = string.Empty;");
			builder.AppendLine($"    public string {descriptionProperty} {{ get; set; }} = string.Empty;");
			builder.AppendLine("    public string Password { get; set; } = string.Empty;");
			builder.AppendLine($"    public AuditMeta{index}? Meta {{ get; set; }}");
			builder.AppendLine($"    public List<AuditItem{index}> Items {{ get; set; }} = [];");
			builder.AppendLine("}");
			builder.AppendLine();
			builder.AppendLine("[AuditProvider]");
			builder.AppendLine($"public partial class AuditEntityProvider{index}");
			builder.AppendLine("{");
			builder.AppendLine("    [AuditIgnore(nameof(AuditEntity" + index + ".Password))]");
			builder.AppendLine("    [AuditCollectionKey(nameof(entity.Items), nameof(AuditItem" + index + ".Id))]");
			builder.AppendLine($"    public partial IEnumerable<PropertyValue> GetPropertyValues(AuditEntity{index} entity);");
			builder.AppendLine();
			builder.AppendLine($"    public IEnumerable<PropertyValue> GetPropertyValues(AuditMeta{index} entity)");
			builder.AppendLine("    {");
			builder.AppendLine($"        yield return new PropertyValue(\"{syntheticPath}\", entity.ChangedAt is not null);");
			builder.AppendLine("    }");
			builder.AppendLine("}");
			return builder.ToString();
		}
	}
}