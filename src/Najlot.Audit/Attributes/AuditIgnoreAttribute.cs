namespace Najlot.Audit.Attributes;

/// <summary>
/// Excludes one property path from the generated audit output.
/// </summary>
/// <param name="path">The property path that should be omitted from auditing.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class AuditIgnoreAttribute(string path) : Attribute
{
	/// <summary>
	/// Gets the property path that should be ignored when property values are generated.
	/// </summary>
	public string Path { get; } = path;
}