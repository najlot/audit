using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class CustomizedComplexUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
	public string Password { get; set; } = string.Empty;
}

public class CustomizedComplexMetaEntity
{
	public DateTime CreatedAt { get; set; }
	public DateTime ChangedAt { get; set; }
	public DateTime? DeletedAt { get; set; }
}

public class CustomizedComplexOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
	public CustomizedComplexMetaEntity Meta { get; set; } = null!;
}

public class DefaultComplexUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
	public string Password { get; set; } = string.Empty;
}

public class DefaultComplexMetaEntity
{
	public DateTime CreatedAt { get; set; }
	public DateTime ChangedAt { get; set; }
	public DateTime? DeletedAt { get; set; }
}

public class DefaultComplexOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
	public DefaultComplexMetaEntity Meta { get; set; } = null!;
}

[AuditProvider]
internal partial class CustomizedOrderPropertyValuesProvider
{
	public partial IEnumerable<PropertyValue> GetOrderEntityPropertyValues(CustomizedComplexOrderEntity entity);

	public static IEnumerable<PropertyValue> GetMetaEntityPropertyValues(CustomizedComplexMetaEntity entity)
	{
		yield return new PropertyValue(nameof(CustomizedComplexMetaEntity.CreatedAt), entity.CreatedAt);
		yield return new PropertyValue(nameof(CustomizedComplexMetaEntity.ChangedAt), entity.ChangedAt);
		yield return new PropertyValue("IsDeleted", entity.DeletedAt is null);
	}

	[AuditIgnore(nameof(CustomizedComplexUserEntity.Password))]
	public static partial IEnumerable<PropertyValue> GetPropertyValues(CustomizedComplexUserEntity entity);
}

[AuditProvider]
internal partial class DefaultComplexUserPropertyValuesProvider
{
	[AuditIgnore(nameof(DefaultComplexUserEntity.Password))]
	public static partial IEnumerable<PropertyValue> GetPropertyValues(DefaultComplexUserEntity entity);
}

[AuditProvider]
internal partial class DefaultComplexOrderPropertyValuesProvider
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(DefaultComplexOrderEntity entity);
}

public class ComplexGeneratedAuditTests
{
	[Fact]
	public void GetChanges_provides_customized_changes()
	{
		var audit = new Audit();
		audit.RegisterProvider<CustomizedOrderPropertyValuesProvider>();

		var entity = new CustomizedComplexOrderEntity
		{
			Id = Guid.NewGuid(),
			Total = 100m,
			Meta = new CustomizedComplexMetaEntity
			{
				CreatedAt = new DateTime(2020, 12, 24, 01, 02, 03, 04, DateTimeKind.Utc),
				ChangedAt = new DateTime(2020, 12, 24, 01, 02, 03, 04, DateTimeKind.Utc),
				DeletedAt = null
			}
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Total = 125m;
		entity.Meta.DeletedAt = DateTime.UtcNow;

		var changes = snapshot.GetChanges().ToList();
		Assert.Equal(2, changes.Count);

		var totalChange = changes.Single(x => x.Path == "Total");
		Assert.Equal(100m, totalChange.OldValue);
		Assert.Equal(125m, totalChange.NewValue);

		var metaDeletedAtChange = changes.Single(x => x.Path == "Meta.IsDeleted");
		Assert.True(Assert.IsType<bool>(metaDeletedAtChange.OldValue));
		Assert.False(Assert.IsType<bool>(metaDeletedAtChange.NewValue));
	}

	[Fact]
	public void GetChanges_provides_changes()
	{
		var deletedTime = new DateTime(2021, 01, 01, 00, 00, 00, DateTimeKind.Utc);
		var audit = new Audit();
		audit.RegisterProvider<DefaultComplexUserPropertyValuesProvider>();
		audit.RegisterProvider<DefaultComplexOrderPropertyValuesProvider>();

		var entity = new DefaultComplexOrderEntity
		{
			Id = Guid.NewGuid(),
			Total = 100m,
			Meta = new DefaultComplexMetaEntity
			{
				CreatedAt = new DateTime(2020, 12, 24, 01, 02, 03, 04, DateTimeKind.Utc),
				ChangedAt = new DateTime(2020, 12, 24, 01, 02, 03, 04, DateTimeKind.Utc),
				DeletedAt = null
			}
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Total = 125m;
		entity.Meta.DeletedAt = deletedTime;

		var changes = snapshot.GetChanges().ToList();
		Assert.Equal(2, changes.Count);

		var totalChange = changes.Single(x => x.Path == "Total");
		Assert.Equal(100m, totalChange.OldValue);
		Assert.Equal(125m, totalChange.NewValue);

		var metaDeletedAtChange = changes.Single(x => x.Path == "Meta.DeletedAt");
		Assert.Null(metaDeletedAtChange.OldValue);
		Assert.Equal(deletedTime, metaDeletedAtChange.NewValue);
	}
}