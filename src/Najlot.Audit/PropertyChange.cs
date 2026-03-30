namespace Najlot.Audit;


/// <summary>
/// Represents one detected change between a snapshot and the current entity state.
/// </summary>
/// <param name="path">The property path that changed.</param>
/// <param name="oldValue">The value captured in the original snapshot.</param>
/// <param name="newValue">The current value after the change.</param>
public readonly struct PropertyChange(
	string path,
	object? oldValue,
	object? newValue)
{
	/// <summary>
	/// Gets the property path that changed.
	/// </summary>
	public string Path { get; } = path;
	/// <summary>
	/// Gets the value captured in the original snapshot.
	/// </summary>
	public object? OldValue { get; } = oldValue;
	/// <summary>
	/// Gets the current value after the change.
	/// </summary>
	public object? NewValue { get; } = newValue;
}