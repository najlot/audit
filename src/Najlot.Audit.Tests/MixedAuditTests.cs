using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class MixedUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
	public string Password { get; set; } = string.Empty;
}

public class MixedOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
}

[AuditProvider]
internal partial class MixedUserPropertyValuesProvider
{
	[AuditIgnore(nameof(MixedUserEntity.Password))]
	private partial IEnumerable<PropertyValue> GetPropertyValuesCore(MixedUserEntity entity);

	public IEnumerable<PropertyValue> GetPropertyValues(MixedUserEntity entity)
	{
		foreach (var propertyValue in GetPropertyValuesCore(entity))
		{
			yield return propertyValue;
		}

		yield return new PropertyValue("HasPassword", !string.IsNullOrWhiteSpace(entity.Password));
	}

	// This method should not be registeted as provider method, because it is private, but it should still generate code for the method.
	private partial IEnumerable<PropertyValue> GetPropertyValues_method_to_ignore(MixedOrderEntity entity);
}

public class MixedAuditTests
{
	[Fact]
	public void GetChanges_can_be_extended()
	{
		var audit = new Audit();
		audit.RegisterProvider<MixedUserPropertyValuesProvider>();

		var entity = new MixedUserEntity
		{
			Id = Guid.NewGuid(),
			Name = "Max Mustermann",
			Age = 30,
			Password = "secret"
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Age = 31;
		entity.Password = "";

		var changes = snapshot.GetChanges().ToList();
		Assert.Equal(2, changes.Count);

		var ageChange = changes.First(c => c.Path == nameof(MixedUserEntity.Age));
		Assert.Equal(30, ageChange.OldValue);
		Assert.Equal(31, ageChange.NewValue);

		var hasPasswordChange = changes.First(c => c.Path == "HasPassword");
		Assert.Equal(true, hasPasswordChange.OldValue);
		Assert.Equal(false, hasPasswordChange.NewValue);
	}

	[Fact]
	public void Private_methods_are_not_registered()
	{
		var audit = new Audit();
		audit.RegisterProvider<MixedUserPropertyValuesProvider>();

		var entity = new MixedOrderEntity();

		// Its private and should not be registeted.
		Assert.Throws<InvalidOperationException>(() => audit.CreateSnapshot(entity));
	}
}