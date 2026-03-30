using Microsoft.CodeAnalysis;
using System.Text;

namespace Najlot.Audit.SourceGenerator;

internal static class GeneratorSymbolHelpers
{
	public const string AuditProviderAttributeName = "Najlot.Audit.Attributes.AuditProviderAttribute";
	public const string AuditIgnoreAttributeName = "Najlot.Audit.Attributes.AuditIgnoreAttribute";
	public const string AuditCollectionKeyAttributeName = "Najlot.Audit.Attributes.AuditCollectionKeyAttribute";
	public const string PostAuditAttributeName = "Najlot.Audit.Attributes.PostAuditAttribute";

	public static string GetFullyQualifiedName(ISymbol symbol)
	{
		return symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
	}

	public static bool HasAttribute(ISymbol symbol, string attributeMetadataName)
	{
		foreach (var attribute in symbol.GetAttributes())
		{
			if (attribute.AttributeClass?.ToDisplayString() == attributeMetadataName)
			{
				return true;
			}
		}

		return false;
	}

	public static bool IsPropertyValueEnumerable(ITypeSymbol type)
	{
		if (type is not INamedTypeSymbol namedType || namedType.TypeArguments.Length != 1)
		{
			return false;
		}

		if (namedType.Name != "IEnumerable" || namedType.ContainingNamespace?.ToDisplayString() != "System.Collections.Generic")
		{
			return false;
		}

		return namedType.TypeArguments[0] is INamedTypeSymbol itemType &&
			   itemType.Name == "PropertyValue" &&
			   itemType.ContainingNamespace?.ToDisplayString() == "Najlot.Audit";
	}

	public static string SanitizeIdentifier(string value)
	{
		var builder = new StringBuilder(value.Length);

		foreach (var character in value)
		{
			if (char.IsLetterOrDigit(character))
			{
				builder.Append(character);
			}
		}

		return builder.ToString();
	}
}

internal sealed class NamedTypeSymbolComparer : IEqualityComparer<INamedTypeSymbol>
{
	public static NamedTypeSymbolComparer Instance { get; } = new();

	public bool Equals(INamedTypeSymbol? x, INamedTypeSymbol? y)
	{
		return SymbolEqualityComparer.Default.Equals(x, y);
	}

	public int GetHashCode(INamedTypeSymbol obj)
	{
		return SymbolEqualityComparer.Default.GetHashCode(obj);
	}
}