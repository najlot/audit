namespace Najlot.Audit.Attributes;

/// <summary>
/// Specifies the property to use as the stable key for items in an audited collection.
/// </summary>
/// <param name="collectionName">The name of the collection property on the audited entity.</param>
/// <param name="keyName">The name of the item property that uniquely identifies entries in the collection.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class AuditCollectionKeyAttribute(string collectionName, string keyName) : Attribute
{
	/// <summary>
	/// Gets the name of the collection property whose items should be matched by key.
	/// </summary>
	public string CollectionName { get; } = collectionName;

	/// <summary>
	/// Gets the name of the item property used to match collection entries across snapshots.
	/// </summary>
	public string KeyName { get; } = keyName;
}