namespace Najlot.Audit;


/// <summary>
/// Represents a delegate that creates an instance for a requested runtime type.
/// </summary>
/// <param name="type">The type to instantiate.</param>
/// <returns>A new instance of the requested type.</returns>
public delegate object FactoryMethod(Type type);