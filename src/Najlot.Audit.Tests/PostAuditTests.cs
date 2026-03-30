using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class PostUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
	public string Password { get; set; } = string.Empty;
}

public class PostOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
}

[AuditProvider]
internal partial class PostUserPropertyValuesProvider
{
	[AuditIgnore(nameof(PostUserEntity.Password))]
	[PostAudit(nameof(After_GetUserValues))]
	public partial IEnumerable<PropertyValue> GetUserValues(PostUserEntity entity);

	// This method will be called after the default property values have been retrieved,
	// allowing us to add custom properties based on the entity's state.
	private static IEnumerable<PropertyValue> After_GetUserValues(PostUserEntity entity)
	{
		yield return new PropertyValue("HasPassword", !string.IsNullOrWhiteSpace(entity.Password));
	}
}

public class PostAuditTests
{
	[Fact]
	public void GetChanges_can_be_extended()
	{
		var audit = new Audit();
		audit.RegisterProvider<PostUserPropertyValuesProvider>();

		var entity = new PostUserEntity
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

		var ageChange = changes.First(c => c.Path == nameof(PostUserEntity.Age));
		Assert.Equal(30, ageChange.OldValue);
		Assert.Equal(31, ageChange.NewValue);

		var hasPasswordChange = changes.First(c => c.Path == "HasPassword");
		Assert.Equal(true, hasPasswordChange.OldValue);
		Assert.Equal(false, hasPasswordChange.NewValue);
	}
}