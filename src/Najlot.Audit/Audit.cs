using Najlot.Audit.Attributes;
using System.Reflection;

namespace Najlot.Audit;

/// <summary>
/// Registers audit providers and creates snapshots that can be diffed for property changes.
/// </summary>
public partial class Audit : IAudit
{
	private readonly Dictionary<Type, Func<object?, IEnumerable<PropertyValue>>> providers = [];

	/// <summary>
	/// Registers an audit provider delegate for the specified entity type.
	/// </summary>
	/// <typeparam name="T">The entity type handled by the provider.</typeparam>
	/// <param name="method">The delegate that extracts property values from an entity instance.</param>
	/// <returns>The current audit instance so registrations can be chained.</returns>
	public IAudit Register<T>(AuditProviderMethod<T> method)
	{
		if (method == null)
		{
			throw new ArgumentNullException(nameof(method));
		}

		var entityType = typeof(T);
		if (providers.ContainsKey(entityType))
		{
			throw new InvalidOperationException($"A provider is already registered for entity type '{entityType.Name}'.");
		}

		providers.Add(entityType, source => method((T)source!));
		return this;
	}

	/// <summary>
	/// Discovers supported provider methods on a provider type and registers each one.
	/// </summary>
	/// <typeparam name="T">The provider type marked with <see cref="AuditProviderAttribute"/>.</typeparam>
	public IAudit RegisterProvider<T>()
	{
		var providerType = typeof(T);

		if (!Attribute.IsDefined(providerType, typeof(AuditProviderAttribute), inherit: false))
		{
			throw new InvalidOperationException($"Provider type '{providerType.Name}' must be marked with {nameof(AuditProviderAttribute)}.");
		}

		var methods = providerType
			.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
			.Where(IsProviderMethod)
			.ToArray();

		if (methods.Length == 0)
		{
			throw new InvalidOperationException($"Provider type '{providerType.Name}' does not declare any supported provider methods.");
		}

		object? providerInstance = null;

		foreach (var method in methods)
		{
			var entityType = method.GetParameters()[0].ParameterType;

			if (!method.IsStatic && providerInstance is null)
			{
				providerInstance = CreateProviderInstance<T>(providerType);
			}

			RegisterProviderMethod(method, providerInstance);
		}

		return this;
	}

	/// <summary>
	/// Captures the current property values of an entity so later changes can be computed.
	/// </summary>
	/// <typeparam name="T">The entity type being tracked.</typeparam>
	/// <param name="source">The entity instance to snapshot.</param>
	/// <returns>A snapshot that can compare the captured values with the entity's current state.</returns>
	public AuditSnapshot<T> CreateSnapshot<T>(T source)
	{
		if (!providers.TryGetValue(typeof(T), out var getPropertyValues))
		{
			throw new InvalidOperationException($"No provider is registered for entity type '{typeof(T).Name}'.");
		}

		IEnumerable<PropertyValue> GetPropertyValues(T entity) => getPropertyValues(entity);

		var snapshotValues = GetPropertyValues(source).ToDictionary(x => x.Path, x => x.Value);
		return new AuditSnapshot<T>(source, snapshotValues, GetPropertyValues);
	}

	/// <summary>
	/// Determines whether a reflected method has the signature required for an audit provider.
	/// </summary>
	/// <param name="method">The method to evaluate.</param>
	/// <returns><see langword="true"/> when the method can provide audit values; otherwise, <see langword="false"/>.</returns>
	private static bool IsProviderMethod(MethodInfo method)
	{
		if (method.ContainsGenericParameters)
		{
			return false;
		}

		if (!typeof(IEnumerable<PropertyValue>).IsAssignableFrom(method.ReturnType))
		{
			return false;
		}

		return method.GetParameters().Length == 1;
	}

	/// <summary>
	/// Registers a single reflected provider method for its entity parameter type.
	/// </summary>
	/// <param name="method">The provider method to register.</param>
	/// <param name="providerInstance">The instance used for non-static provider methods.</param>
	private void RegisterProviderMethod(MethodInfo method, object? providerInstance)
	{
		var entityType = method.GetParameters()[0].ParameterType;
		if (providers.ContainsKey(entityType))
		{
			throw new InvalidOperationException($"A provider is already registered for entity type '{entityType.Name}'.");
		}

		providers.Add(entityType, CreateAccessor(method, providerInstance));
	}

	/// <summary>
	/// Builds an untyped accessor that invokes a reflected provider method.
	/// </summary>
	/// <param name="method">The reflected provider method.</param>
	/// <param name="providerInstance">The instance used for non-static provider methods.</param>
	/// <returns>An accessor that reads property values from an untyped entity instance.</returns>
	private static Func<object?, IEnumerable<PropertyValue>> CreateAccessor(MethodInfo method, object? providerInstance)
	{
		var entityType = method.GetParameters()[0].ParameterType;
		var delegateType = typeof(AuditProviderMethod<>).MakeGenericType(entityType);
		var typedDelegate = method.CreateDelegate(delegateType, method.IsStatic ? null : providerInstance);
		var factoryMethod = typeof(Audit)
			.GetMethod(nameof(CreateTypedAccessor), BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod(entityType);

		return (Func<object?, IEnumerable<PropertyValue>>)factoryMethod.Invoke(null, [typedDelegate])!;
	}

	/// <summary>
	/// Converts a typed provider delegate into the untyped accessor stored by the runtime.
	/// </summary>
	/// <typeparam name="T">The entity type handled by the provider.</typeparam>
	/// <param name="method">The typed provider delegate.</param>
	/// <returns>An accessor that accepts an untyped entity instance.</returns>
	private static Func<object?, IEnumerable<PropertyValue>> CreateTypedAccessor<T>(AuditProviderMethod<T> method)
	{
		return source => method((T)source!);
	}

	/// <summary>
	/// Creates an instance of the provider type so instance provider methods can be registered.
	/// </summary>
	/// <typeparam name="T">The provider type to create.</typeparam>
	/// <param name="providerType">The runtime provider type.</param>
	/// <returns>A provider instance.</returns>
	private object CreateProviderInstance<T>(Type providerType)
	{
		var instance = Create<T>();
		return instance ?? throw new InvalidOperationException($"Provider type '{providerType.Name}' could not be instantiated.");
	}
}