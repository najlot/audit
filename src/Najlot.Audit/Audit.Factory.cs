using System.Linq.Expressions;
using System.Reflection;

namespace Najlot.Audit;

public partial class Audit
{
	private FactoryMethod? _factory;
	private bool _alwaysUseFactory;

	/// <summary>
	/// Registers a factory used to create providers and other runtime instances.
	/// </summary>
	/// <param name="factory">The factory delegate used to instantiate a requested type.</param>
	/// <param name="alwaysUseFactory">When <see langword="true"/>, the factory is used even if a public parameterless constructor exists.</param>
	/// <returns>The current audit instance so registrations can be chained.</returns>
	public IAudit RegisterFactory(FactoryMethod factory, bool alwaysUseFactory = false)
	{
		_factory = factory ?? throw new ArgumentNullException(nameof(factory));
		_alwaysUseFactory = alwaysUseFactory;
		return this;
	}

	/// <summary>
	/// Creates an instance of the requested type using the configured factory rules.
	/// </summary>
	/// <typeparam name="T">The type to create.</typeparam>
	/// <returns>A new instance of <typeparamref name="T"/>.</returns>
	public T Create<T>()
	{
		if (_factory is not null && (_alwaysUseFactory || !Cache<T>.HasPublicParameterlessCtor))
		{
			return (T)_factory(typeof(T));
		}

		return Cache<T>.Factory();
	}

	private static Func<T> CreateFactory<T>()
	{
		var type = typeof(T);

		if (type.IsValueType)
		{
			return static () => default!;
		}

		var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance, binder: null, Type.EmptyTypes, modifiers: null);
		if (ctor is null)
		{
			return static () => Activator.CreateInstance<T>();
		}

		var newExpression = Expression.New(ctor);
		var lambda = Expression.Lambda<Func<T>>(newExpression);
		return lambda.Compile();
	}

	private static class Cache<T>
	{
		public static readonly bool HasPublicParameterlessCtor =
			typeof(T).GetConstructor(
				BindingFlags.Public | BindingFlags.Instance,
				binder: null,
				Type.EmptyTypes,
				modifiers: null) is not null;

		public static readonly Func<T> Factory = CreateFactory<T>();
	}
}