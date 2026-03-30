namespace Najlot.Audit;

/// <summary>
/// Defines registration and snapshot operations for the audit runtime.
/// </summary>
public interface IAudit
{
	/// <summary>
	/// Registers an audit provider delegate for the specified entity type.
	/// </summary>
	/// <typeparam name="T">The entity type handled by the provider.</typeparam>
	/// <param name="method">The delegate that extracts property values from the entity.</param>
	/// <returns>The current audit instance so registrations can be chained.</returns>
	IAudit Register<T>(AuditProviderMethod<T> method);

	/// <summary>
	/// Discovers and registers provider methods from the specified provider type.
	/// </summary>
	/// <typeparam name="T">The provider type.</typeparam>
	/// <returns>The current audit instance so registrations can be chained.</returns>
	IAudit RegisterProvider<T>();

	/// <summary>
	/// Registers a factory used to create providers and other runtime instances.
	/// </summary>
	/// <param name="factory">The factory delegate used to instantiate a requested type.</param>
	/// <param name="alwaysUseFactory">When <see langword="true"/>, the factory is used even if a public parameterless constructor exists.</param>
	/// <returns>The current audit instance so registrations can be chained.</returns>
	IAudit RegisterFactory(FactoryMethod factory, bool alwaysUseFactory = false);

	/// <summary>
	/// Creates an instance of the requested type using the configured factory rules.
	/// </summary>
	/// <typeparam name="T">The type to create.</typeparam>
	/// <returns>A new instance of <typeparamref name="T"/>.</returns>
	T Create<T>();

	/// <summary>
	/// Captures the current property values of an entity so later changes can be compared.
	/// </summary>
	/// <typeparam name="T">The entity type being tracked.</typeparam>
	/// <param name="source">The entity instance to snapshot.</param>
	/// <returns>An immutable snapshot that can report changes from the captured state.</returns>
	AuditSnapshot<T> CreateSnapshot<T>(T source);
}