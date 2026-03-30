namespace Najlot.Audit.Attributes;

/// <summary>
/// Marks a type as a container for audit provider methods that can be registered by <see cref="Audit.RegisterProvider{T}()"/>
/// or source generators.
/// This attribute is used to indicate that the type contains audit provider methods 
/// and to enable source generators to find them more easily.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public class AuditProviderAttribute : Attribute
{
}