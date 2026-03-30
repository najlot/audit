namespace Najlot.Audit;


/// <summary>
/// Represents a delegate that extracts the current audit values from an entity instance.
/// </summary>
/// <typeparam name="T">The entity type being audited.</typeparam>
/// <param name="entity">The entity instance to read.</param>
/// <returns>The property values that should participate in auditing.</returns>
public delegate IEnumerable<PropertyValue> AuditProviderMethod<in T>(T entity);