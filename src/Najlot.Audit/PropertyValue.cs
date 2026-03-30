namespace Najlot.Audit;


/// <summary>
/// Represents one audited property value captured from an entity.
/// </summary>
/// <param name="path">The property path that was read.</param>
/// <param name="value">The captured property value.</param>
public readonly struct PropertyValue(string path, object? value)
{
	/// <summary>
	/// Gets the property path that was read.
	/// </summary>
	public string Path { get; } = path;
	/// <summary>
	/// Gets the captured property value.
	/// </summary>
	public object? Value { get; } = value;
}