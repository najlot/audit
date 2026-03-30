namespace Najlot.Audit;

/// <summary>
/// Represents a captured set of property values for an entity at a specific point in time.
/// </summary>
/// <typeparam name="T">The type of entity represented by the snapshot.</typeparam>
/// <param name="source">The entity instance whose values were captured.</param>
/// <param name="snapshotValues">The property values recorded when the snapshot was created.</param>
/// <param name="getPropertyValues">The accessor used to read the entity's current property values.</param>
public readonly struct AuditSnapshot<T>(
	T source,
	IReadOnlyDictionary<string, object?> snapshotValues,
	Func<T, IEnumerable<PropertyValue>> getPropertyValues)
{
	/// <summary>
	/// Compares the current entity state with the captured snapshot and returns the detected changes.
	/// </summary>
	/// <returns>A sequence describing changed and newly added property values.</returns>
	public IEnumerable<PropertyChange> GetChanges()
	{
		var currentValues = getPropertyValues(source).ToDictionary(x => x.Path, x => x.Value);

		foreach (var kvp in snapshotValues)
		{
			var path = kvp.Key;
			var oldValue = kvp.Value;
			currentValues.TryGetValue(path, out var newValue);
			if (!Equals(oldValue, newValue))
			{
				yield return new PropertyChange(path, oldValue, newValue);
			}
			currentValues.Remove(path);
		}

		// Any remaining properties in currentValues are new properties that were not in the snapshot
		foreach (var kvp in currentValues)
		{
			yield return new PropertyChange(kvp.Key, null, kvp.Value);
		}
	}
}