using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Najlot.Audit.SourceGenerator;

[Generator]
public sealed class AuditProviderGenerator : IIncrementalGenerator
{
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		var providerTypes = context.SyntaxProvider.ForAttributeWithMetadataName(
			GeneratorSymbolHelpers.AuditProviderAttributeName,
			predicate: static (node, _) => node is ClassDeclarationSyntax,
			transform: static (syntaxContext, _) => (INamedTypeSymbol)syntaxContext.TargetSymbol);

		var compilationAndProviders = context.CompilationProvider.Combine(providerTypes.Collect());

		context.RegisterSourceOutput(compilationAndProviders, static (productionContext, source) =>
		{
			var (compilation, providerTypes) = source;
			var distinctProviderTypes = providerTypes
				.Distinct(NamedTypeSymbolComparer.Instance)
				.Where(static providerType => providerType.TypeParameters.Length == 0)
				.ToArray();

			foreach (var providerType in distinctProviderTypes)
			{
				var methods = GetTargetMethods(compilation, providerType);
				if (methods.IsDefaultOrEmpty)
				{
					continue;
				}

				var generatedSource = RenderProvider(providerType, methods);
				productionContext.AddSource(GetHintName(providerType), SourceText.From(generatedSource, Encoding.UTF8));
			}
		});
	}

	private static ImmutableArray<ProviderMethodInfo> GetTargetMethods(Compilation compilation, INamedTypeSymbol providerType)
	{
		var availableProviderMethods = GetAvailableProviderMethods(providerType);

		var methods = ImmutableArray.CreateBuilder<ProviderMethodInfo>();
		var seenSignatures = new HashSet<string>(StringComparer.Ordinal);

		foreach (var syntaxReference in providerType.DeclaringSyntaxReferences)
		{
			if (syntaxReference.GetSyntax() is not ClassDeclarationSyntax classDeclaration)
			{
				continue;
			}

			var semanticModel = compilation.GetSemanticModel(classDeclaration.SyntaxTree);

			foreach (var methodDeclaration in classDeclaration.Members.OfType<MethodDeclarationSyntax>())
			{
				if (!methodDeclaration.Modifiers.Any(SyntaxKind.PartialKeyword) ||
					methodDeclaration.Body is not null ||
					methodDeclaration.ExpressionBody is not null)
				{
					continue;
				}

				if (semanticModel.GetDeclaredSymbol(methodDeclaration) is not IMethodSymbol methodSymbol ||
					!IsEligibleProviderMethod(methodSymbol))
				{
					continue;
				}

				var parameterTypeName = GeneratorSymbolHelpers.GetFullyQualifiedName(methodSymbol.Parameters[0].Type);
				var signatureKey = $"{methodSymbol.Name}:{methodSymbol.IsStatic}:{parameterTypeName}";
				if (!seenSignatures.Add(signatureKey))
				{
					continue;
				}

				var ignoredPaths = GetIgnoredPaths(methodSymbol);
				var collectionKeyPaths = GetCollectionKeyPaths(methodSymbol);
				var postAuditMethodName = GetPostAuditMethodName(methodSymbol);

				methods.Add(new ProviderMethodInfo(
					methodSymbol.Name,
					methodSymbol.DeclaredAccessibility,
					methodSymbol.IsStatic,
					methodSymbol.Parameters[0].Name,
					parameterTypeName,
					ignoredPaths,
					postAuditMethodName,
					GetEntityProperties(methodSymbol, ignoredPaths, availableProviderMethods, collectionKeyPaths)));
			}
		}

		return methods.ToImmutable();
	}

	private static bool IsEligibleProviderMethod(IMethodSymbol methodSymbol)
	{
		if (methodSymbol.MethodKind != MethodKind.Ordinary || methodSymbol.Arity != 0)
		{
			return false;
		}

		if (methodSymbol.Parameters.Length != 1 || methodSymbol.Parameters[0].RefKind != RefKind.None)
		{
			return false;
		}

		return GeneratorSymbolHelpers.IsPropertyValueEnumerable(methodSymbol.ReturnType);
	}

	private static ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> GetAvailableProviderMethods(INamedTypeSymbol providerType)
	{
		var groupedMethods = new Dictionary<ITypeSymbol, List<ProviderMethodReference>>(SymbolEqualityComparer.Default);

		foreach (var method in providerType.GetMembers().OfType<IMethodSymbol>())
		{
			if (!IsEligibleProviderMethod(method))
			{
				continue;
			}

			var parameterType = method.Parameters[0].Type;
			if (!groupedMethods.TryGetValue(parameterType, out var matchingMethods))
			{
				matchingMethods = [];
				groupedMethods.Add(parameterType, matchingMethods);
			}

			matchingMethods.Add(new ProviderMethodReference(method.Name, method.IsStatic, parameterType));
		}

		var result = ImmutableDictionary.CreateBuilder<ITypeSymbol, ImmutableArray<ProviderMethodReference>>(SymbolEqualityComparer.Default);
		foreach (var entry in groupedMethods)
		{
			result.Add(entry.Key, [.. entry.Value]);
		}

		return result.ToImmutable();
	}

	private static ImmutableArray<EntityPropertyInfo> GetEntityProperties(
		IMethodSymbol methodSymbol,
		ImmutableHashSet<string> ignoredPaths,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		ImmutableDictionary<string, ImmutableArray<string>> collectionKeyPaths)
	{
		var properties = ImmutableArray.CreateBuilder<EntityPropertyInfo>();
		var entityType = methodSymbol.Parameters[0].Type;
		var visitedTypes = ImmutableHashSet<ITypeSymbol>.Empty
			.WithComparer(SymbolEqualityComparer.Default)
			.Add(entityType);

		CollectEntityProperties(
			methodSymbol,
			entityType as INamedTypeSymbol,
			[],
			visitedTypes,
			ignoredPaths,
			availableProviderMethods,
			collectionKeyPaths,
			properties);

		return properties.ToImmutable();
	}

	private static ImmutableDictionary<string, ImmutableArray<string>> GetCollectionKeyPaths(IMethodSymbol methodSymbol)
	{
		var collectionKeyPaths = ImmutableDictionary.CreateBuilder<string, ImmutableArray<string>>(StringComparer.Ordinal);

		foreach (var attribute in methodSymbol.GetAttributes())
		{
			if (attribute.AttributeClass?.ToDisplayString() != GeneratorSymbolHelpers.AuditCollectionKeyAttributeName ||
				attribute.ConstructorArguments.Length != 2 ||
				attribute.ConstructorArguments[0].Value is not string collectionPath ||
				attribute.ConstructorArguments[1].Value is not string keyPath ||
				string.IsNullOrWhiteSpace(collectionPath) ||
				string.IsNullOrWhiteSpace(keyPath))
			{
				continue;
			}

			collectionKeyPaths[collectionPath] = SplitPath(keyPath);
		}

		return collectionKeyPaths.ToImmutable();
	}

	private static ImmutableHashSet<string> GetIgnoredPaths(IMethodSymbol methodSymbol)
	{
		var ignoredPaths = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);

		foreach (var attribute in methodSymbol.GetAttributes())
		{
			if (attribute.AttributeClass?.ToDisplayString() != GeneratorSymbolHelpers.AuditIgnoreAttributeName)
			{
				continue;
			}

			foreach (var path in ExtractIgnorePaths(attribute))
			{
				if (!string.IsNullOrWhiteSpace(path))
				{
					ignoredPaths.Add(path);
				}
			}
		}

		return ignoredPaths.ToImmutable();
	}

	private static string? GetPostAuditMethodName(IMethodSymbol methodSymbol)
	{
		foreach (var attribute in methodSymbol.GetAttributes())
		{
			if (attribute.AttributeClass?.ToDisplayString() != GeneratorSymbolHelpers.PostAuditAttributeName ||
				attribute.ConstructorArguments.Length != 1 ||
				attribute.ConstructorArguments[0].Value is not string methodName)
			{
				continue;
			}

			return methodName;
		}

		return null;
	}

	private static IEnumerable<string> ExtractIgnorePaths(AttributeData attribute)
	{
		foreach (var argument in attribute.ConstructorArguments)
		{
			if (argument.Value is string singlePath)
			{
				yield return singlePath;
			}
		}
	}

	private static void CollectEntityProperties(
		IMethodSymbol currentMethod,
		INamedTypeSymbol? entityType,
		ImmutableArray<string> pathSegments,
		ImmutableHashSet<ITypeSymbol> visitedTypes,
		ImmutableHashSet<string> ignoredPaths,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		ImmutableDictionary<string, ImmutableArray<string>> collectionKeyPaths,
		ImmutableArray<EntityPropertyInfo>.Builder properties)
	{
		if (entityType is null)
		{
			return;
		}

		var seenPropertyNames = new HashSet<string>(StringComparer.Ordinal);

		for (var currentType = entityType; currentType is not null && currentType.SpecialType != SpecialType.System_Object; currentType = currentType.BaseType)
		{
			foreach (var property in currentType.GetMembers().OfType<IPropertySymbol>())
			{
				if (property.IsStatic ||
					property.Parameters.Length > 0 ||
					property.GetMethod is null ||
					property.DeclaredAccessibility != Accessibility.Public ||
					!seenPropertyNames.Add(property.Name))
				{
					continue;
				}

				var propertySegments = pathSegments.Add(property.Name);
				var propertyPath = string.Join(".", propertySegments);

				if (IsIgnored(propertyPath, ignoredPaths))
				{
					continue;
				}

				if (TryGetCollectionProperty(
					currentMethod,
					property,
					propertyPath,
					propertySegments,
					visitedTypes,
					ignoredPaths,
					availableProviderMethods,
					collectionKeyPaths,
					out var collectionProperty))
				{
					if (!collectionProperty.CollectionItemProperties.IsDefaultOrEmpty)
					{
						properties.Add(collectionProperty);
					}

					continue;
				}

				if (TryGetNestedProviderMethod(currentMethod, property.Type, availableProviderMethods, out var nestedProviderMethod))
				{
					properties.Add(EntityPropertyInfo.CreateDelegated(propertyPath, propertySegments, nestedProviderMethod));
					continue;
				}

				if (ShouldExpandProperty(property.Type, visitedTypes, out var nestedType))
				{
					CollectEntityProperties(currentMethod, nestedType, propertySegments, visitedTypes.Add(nestedType), ignoredPaths, availableProviderMethods, collectionKeyPaths, properties);
					continue;
				}

				if (ShouldSkipCircularReference(property.Type, visitedTypes))
				{
					continue;
				}

				properties.Add(EntityPropertyInfo.CreateLeaf(propertyPath, propertySegments));
			}
		}
	}

	private static bool TryGetCollectionProperty(
		IMethodSymbol currentMethod,
		IPropertySymbol property,
		string propertyPath,
		ImmutableArray<string> propertySegments,
		ImmutableHashSet<ITypeSymbol> visitedTypes,
		ImmutableHashSet<string> ignoredPaths,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		ImmutableDictionary<string, ImmutableArray<string>> collectionKeyPaths,
		out EntityPropertyInfo collectionProperty)
	{
		if (!TryGetEnumerableElementType(property.Type, out var elementType))
		{
			collectionProperty = null!;
			return false;
		}

		var keyPathSegments = collectionKeyPaths.TryGetValue(propertyPath, out var configuredKeyPathSegments)
			? configuredKeyPathSegments
			: [];

		var itemProperties = GetCollectionItemProperties(
			currentMethod,
			elementType,
			propertySegments,
			visitedTypes,
			ignoredPaths,
			availableProviderMethods,
			collectionKeyPaths);

		collectionProperty = EntityPropertyInfo.CreateCollection(
			propertyPath,
			propertySegments,
			keyPathSegments,
			itemProperties,
			ElementMayBeNull(elementType));

		return true;
	}

	private static ImmutableArray<CollectionItemPropertyInfo> GetCollectionItemProperties(
		IMethodSymbol currentMethod,
		ITypeSymbol elementType,
		ImmutableArray<string> collectionPathSegments,
		ImmutableHashSet<ITypeSymbol> visitedTypes,
		ImmutableHashSet<string> ignoredPaths,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		ImmutableDictionary<string, ImmutableArray<string>> collectionKeyPaths)
	{
		if (TryGetNestedProviderMethod(currentMethod, elementType, availableProviderMethods, out var nestedProviderMethod))
		{
			return [CollectionItemPropertyInfo.CreateDelegated(string.Empty, [], nestedProviderMethod)];
		}

		if (ShouldTreatCollectionElementAsLeaf(elementType) || elementType is not INamedTypeSymbol namedElementType)
		{
			return [CollectionItemPropertyInfo.CreateLeaf(string.Empty, [])];
		}

		var properties = ImmutableArray.CreateBuilder<CollectionItemPropertyInfo>();
		var itemVisitedTypes = visitedTypes.Contains(elementType)
			? visitedTypes
			: visitedTypes.Add(elementType);

		CollectCollectionItemProperties(
			currentMethod,
			namedElementType,
			[],
			collectionPathSegments,
			itemVisitedTypes,
			ignoredPaths,
			availableProviderMethods,
			collectionKeyPaths,
			properties);

		return properties.ToImmutable();
	}

	private static bool ShouldTreatCollectionElementAsLeaf(ITypeSymbol elementType)
	{
		if (elementType is not INamedTypeSymbol namedType)
		{
			return true;
		}

		return namedType.TypeKind != TypeKind.Class ||
			namedType.SpecialType == SpecialType.System_String ||
			namedType.SpecialType == SpecialType.System_Object ||
			IsSystemType(namedType) ||
			ImplementsEnumerable(namedType);
	}

	private static void CollectCollectionItemProperties(
		IMethodSymbol currentMethod,
		INamedTypeSymbol? itemType,
		ImmutableArray<string> relativePathSegments,
		ImmutableArray<string> collectionPathSegments,
		ImmutableHashSet<ITypeSymbol> visitedTypes,
		ImmutableHashSet<string> ignoredPaths,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		ImmutableDictionary<string, ImmutableArray<string>> collectionKeyPaths,
		ImmutableArray<CollectionItemPropertyInfo>.Builder properties)
	{
		if (itemType is null)
		{
			return;
		}

		var seenPropertyNames = new HashSet<string>(StringComparer.Ordinal);

		for (var currentType = itemType; currentType is not null && currentType.SpecialType != SpecialType.System_Object; currentType = currentType.BaseType)
		{
			foreach (var property in currentType.GetMembers().OfType<IPropertySymbol>())
			{
				if (property.IsStatic ||
					property.Parameters.Length > 0 ||
					property.GetMethod is null ||
					property.DeclaredAccessibility != Accessibility.Public ||
					!seenPropertyNames.Add(property.Name))
				{
					continue;
				}

				var itemSegments = relativePathSegments.Add(property.Name);
				var itemPath = string.Join(".", itemSegments);
				var fullPath = string.Join(".", collectionPathSegments.AddRange(itemSegments));

				if (IsIgnored(fullPath, ignoredPaths))
				{
					continue;
				}

				if (TryGetNestedProviderMethod(currentMethod, property.Type, availableProviderMethods, out var nestedProviderMethod))
				{
					properties.Add(CollectionItemPropertyInfo.CreateDelegated(itemPath, itemSegments, nestedProviderMethod));
					continue;
				}

				if (ShouldExpandProperty(property.Type, visitedTypes, out var nestedType))
				{
					CollectCollectionItemProperties(currentMethod, nestedType, itemSegments, collectionPathSegments, visitedTypes.Add(nestedType), ignoredPaths, availableProviderMethods, collectionKeyPaths, properties);
					continue;
				}

				if (ShouldSkipCircularReference(property.Type, visitedTypes))
				{
					continue;
				}

				properties.Add(CollectionItemPropertyInfo.CreateLeaf(itemPath, itemSegments));
			}
		}
	}

	private static bool TryGetNestedProviderMethod(
		IMethodSymbol currentMethod,
		ITypeSymbol propertyType,
		ImmutableDictionary<ITypeSymbol, ImmutableArray<ProviderMethodReference>> availableProviderMethods,
		out ProviderMethodReference providerMethod)
	{
		if (!availableProviderMethods.TryGetValue(propertyType, out var matchingMethods))
		{
			providerMethod = null!;
			return false;
		}

		ProviderMethodReference? selectedMethod = null;
		foreach (var method in matchingMethods)
		{
			if (SymbolEqualityComparer.Default.Equals(method.ParameterType, currentMethod.Parameters[0].Type) ||
				(currentMethod.IsStatic && !method.IsStatic))
			{
				continue;
			}

			if (selectedMethod is not null)
			{
				providerMethod = null!;
				return false;
			}

			selectedMethod = method;
		}

		if (selectedMethod is null)
		{
			providerMethod = null!;
			return false;
		}

		providerMethod = selectedMethod;
		return true;
	}

	private static bool IsIgnored(string propertyPath, ImmutableHashSet<string> ignoredPaths)
	{
		foreach (var ignoredPath in ignoredPaths)
		{
			if (string.Equals(propertyPath, ignoredPath, StringComparison.Ordinal) ||
				propertyPath.StartsWith(ignoredPath + ".", StringComparison.Ordinal))
			{
				return true;
			}
		}

		return false;
	}

	private static bool ShouldSkipCircularReference(ITypeSymbol propertyType, ImmutableHashSet<ITypeSymbol> visitedTypes)
	{
		if (propertyType is not INamedTypeSymbol namedType)
		{
			return false;
		}

		return namedType.TypeKind == TypeKind.Class &&
			namedType.SpecialType != SpecialType.System_String &&
			namedType.SpecialType != SpecialType.System_Object &&
			visitedTypes.Contains(namedType) &&
			!IsSystemType(namedType) &&
			!ImplementsEnumerable(namedType);
	}

	private static bool ShouldExpandProperty(
		ITypeSymbol propertyType,
		ImmutableHashSet<ITypeSymbol> visitedTypes,
		out INamedTypeSymbol nestedType)
	{
		if (propertyType is not INamedTypeSymbol namedType)
		{
			nestedType = null!;
			return false;
		}

		if (namedType.TypeKind != TypeKind.Class ||
			namedType.SpecialType == SpecialType.System_String ||
			namedType.SpecialType == SpecialType.System_Object ||
			visitedTypes.Contains(namedType) ||
			IsSystemType(namedType) ||
			ImplementsEnumerable(namedType))
		{
			nestedType = null!;
			return false;
		}

		nestedType = namedType;
		return true;
	}

	private static bool ImplementsEnumerable(INamedTypeSymbol type)
	{
		if (type.TypeKind == TypeKind.Array)
		{
			return true;
		}

		return type.AllInterfaces.Any(interfaceType =>
			interfaceType.SpecialType == SpecialType.System_Collections_IEnumerable ||
			interfaceType.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
	}

	private static bool TryGetEnumerableElementType(ITypeSymbol type, out ITypeSymbol elementType)
	{
		if (type.SpecialType == SpecialType.System_String)
		{
			elementType = null!;
			return false;
		}

		if (type is IArrayTypeSymbol arrayType)
		{
			elementType = arrayType.ElementType;
			return true;
		}

		if (type is INamedTypeSymbol namedType)
		{
			if (namedType.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
			{
				elementType = namedType.TypeArguments[0];
				return true;
			}

			var enumerableInterface = namedType.AllInterfaces.FirstOrDefault(interfaceType =>
				interfaceType.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);

			if (enumerableInterface is not null)
			{
				elementType = enumerableInterface.TypeArguments[0];
				return true;
			}
		}

		elementType = null!;
		return false;
	}

	private static bool ElementMayBeNull(ITypeSymbol type)
	{
		return !type.IsValueType || type.NullableAnnotation == NullableAnnotation.Annotated;
	}

	private static bool IsSystemType(INamedTypeSymbol type)
	{
		return type.ContainingNamespace?.ToDisplayString() == "System";
	}

	private static string RenderProvider(INamedTypeSymbol providerType, ImmutableArray<ProviderMethodInfo> methods)
	{
		var builder = new StringBuilder();

		builder.AppendLine("// <auto-generated />");
		builder.AppendLine("#nullable enable");

		var namespaceName = providerType.ContainingNamespace.IsGlobalNamespace
			? null
			: providerType.ContainingNamespace.ToDisplayString();

		var indentationLevel = 0;

		if (namespaceName is not null)
		{
			builder.Append("namespace ").Append(namespaceName).AppendLine();
			builder.AppendLine("{");
			indentationLevel++;
		}

		foreach (var containingType in GetContainingTypes(providerType))
		{
			builder.Append(Indent(indentationLevel)).Append(BuildTypeDeclaration(containingType)).AppendLine();
			builder.Append(Indent(indentationLevel)).AppendLine("{");
			indentationLevel++;
		}

		builder.Append(Indent(indentationLevel)).Append(BuildTypeDeclaration(providerType)).AppendLine();
		builder.Append(Indent(indentationLevel)).AppendLine("{");
		indentationLevel++;

		foreach (var method in methods)
		{
			builder.Append(Indent(indentationLevel))
				.Append(GetAccessibilityKeyword(method.Accessibility));

			if (method.IsStatic)
			{
				builder.Append(" static");
			}

			builder.Append(" partial global::System.Collections.Generic.IEnumerable<global::Najlot.Audit.PropertyValue> ")
				.Append(EscapeIdentifier(method.Name))
				.Append('(')
				.Append(method.ParameterTypeName)
				.Append(' ')
				.Append(EscapeIdentifier(method.ParameterName))
				.AppendLine(")");

			builder.Append(Indent(indentationLevel)).AppendLine("{");

			if (method.Properties.IsDefaultOrEmpty && method.PostAuditMethodName is null)
			{
				builder.Append(Indent(indentationLevel + 1)).AppendLine("yield break;");
			}
			else
			{
				for (var propertyIndex = 0; propertyIndex < method.Properties.Length; propertyIndex++)
				{
					var property = method.Properties[propertyIndex];
					RenderProperty(builder, method, property, propertyIndex, indentationLevel + 1, method.ParameterName);
				}

				if (method.PostAuditMethodName is not null)
				{
					RenderPostAuditMethodCall(builder, method, indentationLevel + 1);
				}
			}

			builder.Append(Indent(indentationLevel)).AppendLine("}");
			builder.AppendLine();
		}

		indentationLevel--;
		builder.Append(Indent(indentationLevel)).AppendLine("}");

		foreach (var _ in GetContainingTypes(providerType))
		{
			indentationLevel--;
			builder.Append(Indent(indentationLevel)).AppendLine("}");
		}

		if (namespaceName is not null)
		{
			builder.AppendLine("}");
		}

		return builder.ToString();
	}

	private static ImmutableArray<INamedTypeSymbol> GetContainingTypes(INamedTypeSymbol typeSymbol)
	{
		var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();

		for (var current = typeSymbol.ContainingType; current is not null; current = current.ContainingType)
		{
			builder.Insert(0, current);
		}

		return builder.ToImmutable();
	}

	private static string BuildTypeDeclaration(INamedTypeSymbol typeSymbol)
	{
		var builder = new StringBuilder();
		var accessibility = GetAccessibilityKeyword(typeSymbol.DeclaredAccessibility);

		if (!string.IsNullOrEmpty(accessibility))
		{
			builder.Append(accessibility).Append(' ');
		}

		if (typeSymbol.IsStatic)
		{
			builder.Append("static ");
		}
		else
		{
			if (typeSymbol.IsAbstract)
			{
				builder.Append("abstract ");
			}

			if (typeSymbol.IsSealed)
			{
				builder.Append("sealed ");
			}
		}

		builder.Append("partial class ").Append(EscapeIdentifier(typeSymbol.Name));
		return builder.ToString();
	}

	private static string GetAccessibilityKeyword(Accessibility accessibility)
	{
		return accessibility switch
		{
			Accessibility.Public => "public",
			Accessibility.Internal => "internal",
			Accessibility.Private => "private",
			Accessibility.Protected => "protected",
			Accessibility.ProtectedAndInternal => "private protected",
			Accessibility.ProtectedOrInternal => "protected internal",
			_ => string.Empty
		};
	}

	private static string GetHintName(INamedTypeSymbol providerType)
	{
		return GeneratorSymbolHelpers.SanitizeIdentifier(GeneratorSymbolHelpers.GetFullyQualifiedName(providerType)) + "_AuditProvider.g.cs";
	}

	private static string EscapeIdentifier(string identifier)
	{
		return SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ||
			   SyntaxFacts.GetContextualKeywordKind(identifier) != SyntaxKind.None
			? $"@{identifier}"
			: identifier;
	}

	private static string Indent(int level)
	{
		return new string(' ', level * 4);
	}

	private static string BuildAccessExpression(string parameterName, ImmutableArray<string> pathSegments)
	{
		var builder = new StringBuilder(EscapeIdentifier(parameterName));

		foreach (var segment in pathSegments)
		{
			builder.Append('.').Append(EscapeIdentifier(segment));
		}

		return builder.ToString();
	}

	private static ImmutableArray<string> SplitPath(string path)
	{
		var segments = path
			.Split(['.'], StringSplitOptions.RemoveEmptyEntries)
			.Select(static segment => segment.Trim())
			.Where(static segment => segment.Length > 0);

		return segments.ToImmutableArray();
	}

	private static ImmutableArray<string> BuildGuardExpressions(string parameterName, ImmutableArray<string> pathSegments, bool includeLastSegment)
	{
		var maxSegmentCount = includeLastSegment ? pathSegments.Length : pathSegments.Length - 1;
		if (maxSegmentCount <= 0)
		{
			return [];
		}

		var guards = ImmutableArray.CreateBuilder<string>();
		var builder = new StringBuilder(EscapeIdentifier(parameterName));

		for (var index = 0; index < maxSegmentCount; index++)
		{
			builder.Append('.').Append(EscapeIdentifier(pathSegments[index]));
			guards.Add(builder.ToString());
		}

		return guards.ToImmutable();
	}

	private static string? BuildIgnoredPathCondition(string pathVariableName, ImmutableHashSet<string> ignoredPaths)
	{
		if (ignoredPaths.Count == 0)
		{
			return null;
		}

		var conditions = ignoredPaths
			.Select(ignoredPath => $"{pathVariableName} != \"{ignoredPath}\" && !{pathVariableName}.StartsWith(\"{ignoredPath}.\", global::System.StringComparison.Ordinal)")
			.ToArray();

		return conditions.Length == 0 ? null : string.Join(" && ", conditions);
	}

	private static void RenderProperty(
		StringBuilder builder,
		ProviderMethodInfo method,
		EntityPropertyInfo property,
		int propertyIndex,
		int indentationLevel,
		string baseExpression)
	{
		var accessExpression = BuildAccessExpression(baseExpression, property.PathSegments);
		var guardExpressions = BuildGuardExpressions(baseExpression, property.PathSegments, includeLastSegment: property.Kind is EntityPropertyKind.Delegated or EntityPropertyKind.Collection);

		OpenGuards(builder, indentationLevel, guardExpressions);

		switch (property.Kind)
		{
			case EntityPropertyKind.Delegated:
				RenderDelegatedProperty(builder, method, property, propertyIndex, indentationLevel + guardExpressions.Length, accessExpression);
				break;
			case EntityPropertyKind.Collection:
				RenderCollectionProperty(builder, method, property, propertyIndex, indentationLevel + guardExpressions.Length, accessExpression);
				break;
			default:
				builder.Append(Indent(indentationLevel + guardExpressions.Length))
					.Append("yield return new global::Najlot.Audit.PropertyValue(\"")
					.Append(property.Path)
					.Append("\", ")
					.Append(accessExpression)
					.AppendLine(");");
				break;
		}

		CloseGuards(builder, indentationLevel, guardExpressions);
	}

	private static void RenderPostAuditMethodCall(StringBuilder builder, ProviderMethodInfo method, int indentationLevel)
	{
		var postAuditValueName = $"postAuditPropertyValue_{method.Name}";

		builder.Append(Indent(indentationLevel))
			.Append("foreach (var ")
			.Append(postAuditValueName)
			.Append(" in ")
			.Append(EscapeIdentifier(method.PostAuditMethodName!))
			.Append('(')
			.Append(EscapeIdentifier(method.ParameterName))
			.AppendLine("))");
		builder.Append(Indent(indentationLevel)).AppendLine("{");
		builder.Append(Indent(indentationLevel + 1))
			.Append("yield return ")
			.Append(postAuditValueName)
			.AppendLine(";");
		builder.Append(Indent(indentationLevel)).AppendLine("}");
	}

	private static void RenderDelegatedProperty(
		StringBuilder builder,
		ProviderMethodInfo method,
		EntityPropertyInfo property,
		int propertyIndex,
		int indentationLevel,
		string accessExpression)
	{
		var nestedValueName = $"nestedPropertyValue{propertyIndex}";
		var nestedPathName = $"nestedPropertyPath{propertyIndex}";

		builder.Append(Indent(indentationLevel))
			.Append("foreach (var ")
			.Append(nestedValueName)
			.Append(" in ")
			.Append(EscapeIdentifier(property.ProviderMethod!.Name))
			.Append('(')
			.Append(accessExpression)
			.AppendLine("))");
		builder.Append(Indent(indentationLevel)).AppendLine("{");
		builder.Append(Indent(indentationLevel + 1))
			.Append("var ")
			.Append(nestedPathName)
			.Append(" = \"")
			.Append(property.Path)
			.Append(".\" + ")
			.Append(nestedValueName)
			.AppendLine(".Path;");

		var ignoredCondition = BuildIgnoredPathCondition(nestedPathName, method.IgnoredPaths);
		if (ignoredCondition is not null)
		{
			builder.Append(Indent(indentationLevel + 1))
				.Append("if (")
				.Append(ignoredCondition)
				.AppendLine(")");
			builder.Append(Indent(indentationLevel + 1)).AppendLine("{");
		}

		builder.Append(Indent(indentationLevel + (ignoredCondition is null ? 1 : 2)))
			.Append("yield return new global::Najlot.Audit.PropertyValue(")
			.Append(nestedPathName)
			.Append(", ")
			.Append(nestedValueName)
			.AppendLine(".Value);");

		if (ignoredCondition is not null)
		{
			builder.Append(Indent(indentationLevel + 1)).AppendLine("}");
		}

		builder.Append(Indent(indentationLevel)).AppendLine("}");
	}

	private static void RenderCollectionProperty(
		StringBuilder builder,
		ProviderMethodInfo method,
		EntityPropertyInfo property,
		int propertyIndex,
		int indentationLevel,
		string collectionExpression)
	{
		var collectionItemName = $"collectionItem{propertyIndex}";
		var collectionPathName = $"collectionPath{propertyIndex}";
		var collectionIndexName = $"collectionIndex{propertyIndex}";
		var usesIndexKey = property.CollectionKeyPathSegments.Length == 0;
		var keyAccessExpression = usesIndexKey ? null : BuildAccessExpression(collectionItemName, property.CollectionKeyPathSegments);
		var keyGuardExpressions = usesIndexKey ? [] : BuildGuardExpressions(collectionItemName, property.CollectionKeyPathSegments, includeLastSegment: false);

		if (usesIndexKey)
		{
			builder.Append(Indent(indentationLevel))
				.Append("var ")
				.Append(collectionIndexName)
				.AppendLine(" = 0;");
		}

		builder.Append(Indent(indentationLevel))
			.Append("foreach (var ")
			.Append(collectionItemName)
			.Append(" in ")
			.Append(collectionExpression)
			.AppendLine(")");
		builder.Append(Indent(indentationLevel)).AppendLine("{");

		var contentIndentationLevel = indentationLevel + 1;

		if (usesIndexKey)
		{
			builder.Append(Indent(contentIndentationLevel))
				.Append("var ")
				.Append(collectionPathName)
				.Append(" = \"")
				.Append(property.Path)
				.Append("[\" + ")
				.Append(collectionIndexName)
				.AppendLine(" + \"]\";");
			builder.Append(Indent(contentIndentationLevel))
				.Append(collectionIndexName)
				.AppendLine("++;");
		}

		if (property.CollectionElementMayBeNull)
		{
			builder.Append(Indent(contentIndentationLevel))
				.Append("if (")
				.Append(collectionItemName)
				.AppendLine(" is not null)");
			builder.Append(Indent(contentIndentationLevel)).AppendLine("{");
			contentIndentationLevel++;
		}

		OpenGuards(builder, contentIndentationLevel, keyGuardExpressions);
		contentIndentationLevel += keyGuardExpressions.Length;

		if (!usesIndexKey)
		{
			builder.Append(Indent(contentIndentationLevel))
				.Append("var ")
				.Append(collectionPathName)
				.Append(" = \"")
				.Append(property.Path)
				.Append("[\" + ")
				.Append(keyAccessExpression)
				.AppendLine(" + \"]\";");
		}

		for (var itemPropertyIndex = 0; itemPropertyIndex < property.CollectionItemProperties.Length; itemPropertyIndex++)
		{
			RenderCollectionItemProperty(builder, method, property, property.CollectionItemProperties[itemPropertyIndex], propertyIndex, itemPropertyIndex, contentIndentationLevel, collectionItemName, collectionPathName);
		}

		CloseGuards(builder, contentIndentationLevel - keyGuardExpressions.Length, keyGuardExpressions);

		if (property.CollectionElementMayBeNull)
		{
			builder.Append(Indent(indentationLevel + 1)).AppendLine("}");
		}

		builder.Append(Indent(indentationLevel)).AppendLine("}");
	}

	private static void RenderCollectionItemProperty(
		StringBuilder builder,
		ProviderMethodInfo method,
		EntityPropertyInfo collectionProperty,
		CollectionItemPropertyInfo itemProperty,
		int propertyIndex,
		int itemPropertyIndex,
		int indentationLevel,
		string collectionItemName,
		string collectionPathName)
	{
		var accessExpression = BuildAccessExpression(collectionItemName, itemProperty.PathSegments);
		var guardExpressions = BuildGuardExpressions(collectionItemName, itemProperty.PathSegments, includeLastSegment: itemProperty.Kind == EntityPropertyKind.Delegated);

		OpenGuards(builder, indentationLevel, guardExpressions);

		if (itemProperty.Kind == EntityPropertyKind.Delegated)
		{
			var nestedValueName = $"nestedCollectionPropertyValue{propertyIndex}_{itemPropertyIndex}";
			var nestedPathName = $"nestedCollectionPropertyPath{propertyIndex}_{itemPropertyIndex}";
			var normalizedPathName = $"normalizedNestedCollectionPropertyPath{propertyIndex}_{itemPropertyIndex}";
			var itemPathPrefix = itemProperty.Path.Length == 0 ? string.Empty : "." + itemProperty.Path;

			builder.Append(Indent(indentationLevel + guardExpressions.Length))
				.Append("foreach (var ")
				.Append(nestedValueName)
				.Append(" in ")
				.Append(EscapeIdentifier(itemProperty.ProviderMethod!.Name))
				.Append('(')
				.Append(accessExpression)
				.AppendLine("))");
			builder.Append(Indent(indentationLevel + guardExpressions.Length)).AppendLine("{");
			builder.Append(Indent(indentationLevel + guardExpressions.Length + 1))
				.Append("var ")
				.Append(nestedPathName)
				.Append(" = ")
				.Append(collectionPathName)
				.Append(" + \"")
				.Append(itemPathPrefix)
				.Append(".\" + ")
				.Append(nestedValueName)
				.AppendLine(".Path;");
			builder.Append(Indent(indentationLevel + guardExpressions.Length + 1))
				.Append("var ")
				.Append(normalizedPathName)
				.Append(" = \"")
				.Append(collectionProperty.Path)
				.Append(itemPathPrefix)
				.Append(".\" + ")
				.Append(nestedValueName)
				.AppendLine(".Path;");

			var ignoredCondition = BuildIgnoredPathCondition(normalizedPathName, method.IgnoredPaths);
			if (ignoredCondition is not null)
			{
				builder.Append(Indent(indentationLevel + guardExpressions.Length + 1))
					.Append("if (")
					.Append(ignoredCondition)
					.AppendLine(")");
				builder.Append(Indent(indentationLevel + guardExpressions.Length + 1)).AppendLine("{");
			}

			builder.Append(Indent(indentationLevel + guardExpressions.Length + (ignoredCondition is null ? 1 : 2)))
				.Append("yield return new global::Najlot.Audit.PropertyValue(")
				.Append(nestedPathName)
				.Append(", ")
				.Append(nestedValueName)
				.AppendLine(".Value);");

			if (ignoredCondition is not null)
			{
				builder.Append(Indent(indentationLevel + guardExpressions.Length + 1)).AppendLine("}");
			}

			builder.Append(Indent(indentationLevel + guardExpressions.Length)).AppendLine("}");
		}
		else
		{
			builder.Append(Indent(indentationLevel + guardExpressions.Length))
				.Append("yield return new global::Najlot.Audit.PropertyValue(")
				.Append(collectionPathName)
				.Append(itemProperty.Path.Length == 0 ? string.Empty : " + \"." + itemProperty.Path + "\"")
				.Append(", ")
				.Append(accessExpression)
				.AppendLine(");");
		}

		CloseGuards(builder, indentationLevel, guardExpressions);
	}

	private static void OpenGuards(StringBuilder builder, int indentationLevel, ImmutableArray<string> guardExpressions)
	{
		for (var guardIndex = 0; guardIndex < guardExpressions.Length; guardIndex++)
		{
			builder.Append(Indent(indentationLevel + guardIndex))
				.Append("if (")
				.Append(guardExpressions[guardIndex])
				.AppendLine(" is not null)");
			builder.Append(Indent(indentationLevel + guardIndex)).AppendLine("{");
		}
	}

	private static void CloseGuards(StringBuilder builder, int indentationLevel, ImmutableArray<string> guardExpressions)
	{
		for (var guardIndex = guardExpressions.Length - 1; guardIndex >= 0; guardIndex--)
		{
			builder.Append(Indent(indentationLevel + guardIndex)).AppendLine("}");
		}
	}

	private sealed class ProviderMethodInfo
	{
		public ProviderMethodInfo(
			string name,
			Accessibility accessibility,
			bool isStatic,
			string parameterName,
			string parameterTypeName,
			ImmutableHashSet<string> ignoredPaths,
			string? postAuditMethodName,
			ImmutableArray<EntityPropertyInfo> properties)
		{
			Name = name;
			Accessibility = accessibility;
			IsStatic = isStatic;
			ParameterName = parameterName;
			ParameterTypeName = parameterTypeName;
			IgnoredPaths = ignoredPaths;
			PostAuditMethodName = postAuditMethodName;
			Properties = properties;
		}

		public string Name { get; }
		public Accessibility Accessibility { get; }
		public bool IsStatic { get; }
		public string ParameterName { get; }
		public string ParameterTypeName { get; }
		public ImmutableHashSet<string> IgnoredPaths { get; }
		public string? PostAuditMethodName { get; }
		public ImmutableArray<EntityPropertyInfo> Properties { get; }
	}

	private sealed class ProviderMethodReference
	{
		public ProviderMethodReference(string name, bool isStatic, ITypeSymbol parameterType)
		{
			Name = name;
			IsStatic = isStatic;
			ParameterType = parameterType;
		}

		public string Name { get; }
		public bool IsStatic { get; }
		public ITypeSymbol ParameterType { get; }
	}

	private enum EntityPropertyKind
	{
		Leaf,
		Delegated,
		Collection
	}

	private sealed class EntityPropertyInfo
	{
		private EntityPropertyInfo(
			string path,
			ImmutableArray<string> pathSegments,
			EntityPropertyKind kind,
			ProviderMethodReference? providerMethod,
			ImmutableArray<string> collectionKeyPathSegments,
			ImmutableArray<CollectionItemPropertyInfo> collectionItemProperties,
			bool collectionElementMayBeNull)
		{
			Path = path;
			PathSegments = pathSegments;
			Kind = kind;
			ProviderMethod = providerMethod;
			CollectionKeyPathSegments = collectionKeyPathSegments;
			CollectionItemProperties = collectionItemProperties;
			CollectionElementMayBeNull = collectionElementMayBeNull;
		}

		public static EntityPropertyInfo CreateLeaf(string path, ImmutableArray<string> pathSegments)
		{
			return new EntityPropertyInfo(path, pathSegments, EntityPropertyKind.Leaf, null, [], [], false);
		}

		public static EntityPropertyInfo CreateDelegated(string path, ImmutableArray<string> pathSegments, ProviderMethodReference providerMethod)
		{
			return new EntityPropertyInfo(path, pathSegments, EntityPropertyKind.Delegated, providerMethod, [], [], false);
		}

		public static EntityPropertyInfo CreateCollection(
			string path,
			ImmutableArray<string> pathSegments,
			ImmutableArray<string> collectionKeyPathSegments,
			ImmutableArray<CollectionItemPropertyInfo> collectionItemProperties,
			bool collectionElementMayBeNull)
		{
			return new EntityPropertyInfo(
				path,
				pathSegments,
				EntityPropertyKind.Collection,
				null,
				collectionKeyPathSegments,
				collectionItemProperties,
				collectionElementMayBeNull);
		}

		public string Path { get; }
		public ImmutableArray<string> PathSegments { get; }
		public EntityPropertyKind Kind { get; }
		public ProviderMethodReference? ProviderMethod { get; }
		public ImmutableArray<string> CollectionKeyPathSegments { get; }
		public ImmutableArray<CollectionItemPropertyInfo> CollectionItemProperties { get; }
		public bool CollectionElementMayBeNull { get; }
	}

	private sealed class CollectionItemPropertyInfo
	{
		private CollectionItemPropertyInfo(string path, ImmutableArray<string> pathSegments, EntityPropertyKind kind, ProviderMethodReference? providerMethod)
		{
			Path = path;
			PathSegments = pathSegments;
			Kind = kind;
			ProviderMethod = providerMethod;
		}

		public static CollectionItemPropertyInfo CreateLeaf(string path, ImmutableArray<string> pathSegments)
		{
			return new CollectionItemPropertyInfo(path, pathSegments, EntityPropertyKind.Leaf, null);
		}

		public static CollectionItemPropertyInfo CreateDelegated(string path, ImmutableArray<string> pathSegments, ProviderMethodReference providerMethod)
		{
			return new CollectionItemPropertyInfo(path, pathSegments, EntityPropertyKind.Delegated, providerMethod);
		}

		public string Path { get; }
		public ImmutableArray<string> PathSegments { get; }
		public EntityPropertyKind Kind { get; }
		public ProviderMethodReference? ProviderMethod { get; }
	}
}