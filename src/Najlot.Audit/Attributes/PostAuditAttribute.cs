namespace Najlot.Audit.Attributes;

/// <summary>
/// Identifies a method that should run after generated audit values have been collected.
/// </summary>
/// <param name="methodName">The name of the post-processing method to invoke.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PostAuditAttribute(string methodName) : Attribute
{
	/// <summary>
	/// Gets the name of the method that augments the generated property values.
	/// </summary>
	public string MethodName { get; } = methodName;
}