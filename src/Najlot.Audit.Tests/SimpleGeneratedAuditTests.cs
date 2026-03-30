using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class SimpleGeneratedUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
	public string Password { get; set; } = string.Empty;
	public DateTime LastLoginAt { get; set; }
}

public class SimpleGeneratedOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
}

[AuditProvider]
internal partial class UserPropertyValuesProvider
{
	[AuditIgnore(nameof(SimpleGeneratedUserEntity.Password))]
	[AuditIgnore(nameof(SimpleGeneratedUserEntity.LastLoginAt))]
	public static partial IEnumerable<PropertyValue> GetPropertyValues(SimpleGeneratedUserEntity entity);
}

[AuditProvider]
internal partial class OrderPropertyValuesProvider
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(SimpleGeneratedOrderEntity entity);
}

public class SimpleGeneratedAuditTests
{
	[Fact]
	public void GetChanges_provides_changes()
	{
		var audit = new Audit();
		audit.RegisterProvider<UserPropertyValuesProvider>();
		audit.RegisterProvider<OrderPropertyValuesProvider>();

		var entity = new SimpleGeneratedUserEntity
		{
			Id = Guid.NewGuid(),
			Name = "Max Mustermann",
			Age = 30,
			Password = "secret-1",
			LastLoginAt = new DateTime(2024, 01, 02, 03, 04, 05, DateTimeKind.Utc)
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Age = 31;
		entity.Password = "secret-2";
		entity.LastLoginAt = entity.LastLoginAt.AddDays(1);

		var changes = snapshot.GetChanges().ToList();
		Assert.Single(changes);

		var change = changes.Single();
		Assert.Equal(nameof(SimpleGeneratedUserEntity.Age), change.Path);
		Assert.Equal(30, change.OldValue);
		Assert.Equal(31, change.NewValue);
		Assert.DoesNotContain(changes, x => x.Path == nameof(SimpleGeneratedUserEntity.Password));
		Assert.DoesNotContain(changes, x => x.Path == nameof(SimpleGeneratedUserEntity.LastLoginAt));
	}

	[Fact]
	public void CreateSnapshot_UsesInstanceProviderMethods()
	{
		var audit = new Audit();
		audit.RegisterProvider<UserPropertyValuesProvider>();
		audit.RegisterProvider<OrderPropertyValuesProvider>();

		var entity = new SimpleGeneratedOrderEntity
		{
			Id = Guid.NewGuid(),
			Total = 100m
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Total = 125m;

		var changes = snapshot.GetChanges().ToList();
		Assert.Single(changes);

		var change = changes.Single();
		Assert.Equal(nameof(SimpleGeneratedOrderEntity.Total), change.Path);
		Assert.Equal(100m, change.OldValue);
		Assert.Equal(125m, change.NewValue);
	}
}