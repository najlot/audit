using Najlot.Audit;
using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class SimpleAuditUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
}

public class SimpleAuditOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
}

[AuditProvider]
public class SimpleUserPropertyValuesProvider
{
	public static IEnumerable<PropertyValue> GetPropertyValues(SimpleAuditUserEntity entity)
	{
		yield return new PropertyValue(nameof(SimpleAuditUserEntity.Id), entity.Id);
		yield return new PropertyValue(nameof(SimpleAuditUserEntity.Name), entity.Name);
		yield return new PropertyValue(nameof(SimpleAuditUserEntity.Age), entity.Age);
	}
}

[AuditProvider]
public class SimpleOrderPropertyValuesProvider
{
	public IEnumerable<PropertyValue> GetPropertyValues(SimpleAuditOrderEntity entity)
	{
		yield return new PropertyValue(nameof(SimpleAuditOrderEntity.Id), entity.Id);
		yield return new PropertyValue(nameof(SimpleAuditOrderEntity.Total), entity.Total);
	}
}

public class SimpleAuditTests
{
	[Fact]
	public void CreateSnapshot_UsesStaticProviderMethods()
	{
		var audit = new Audit();
		audit.RegisterProvider<SimpleUserPropertyValuesProvider>();
		audit.RegisterProvider<SimpleOrderPropertyValuesProvider>();

		var entity = new SimpleAuditUserEntity
		{
			Id = Guid.NewGuid(),
			Name = "Max Mustermann",
			Age = 30
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Age = 31;

		var changes = snapshot.GetChanges().ToList();
		Assert.Single(changes);

		var change = changes.Single();
		Assert.Equal(nameof(SimpleAuditUserEntity.Age), change.Path);
		Assert.Equal(30, change.OldValue);
		Assert.Equal(31, change.NewValue);
	}

	[Fact]
	public void CreateSnapshot_UsesInstanceProviderMethods()
	{
		var audit = new Audit();
		audit.RegisterProvider<SimpleUserPropertyValuesProvider>();
		audit.RegisterProvider<SimpleOrderPropertyValuesProvider>();

		var entity = new SimpleAuditOrderEntity
		{
			Id = Guid.NewGuid(),
			Total = 100m
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Total = 125m;

		var changes = snapshot.GetChanges().ToList();
		Assert.Single(changes);

		var change = changes.Single();
		Assert.Equal(nameof(SimpleAuditOrderEntity.Total), change.Path);
		Assert.Equal(100m, change.OldValue);
		Assert.Equal(125m, change.NewValue);
	}
}