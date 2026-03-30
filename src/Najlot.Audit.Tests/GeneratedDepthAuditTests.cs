using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public sealed class DeepRootEntity
{
	public DeepFirstEntity First { get; set; } = null!;
}

public sealed class DeepFirstEntity
{
	public DeepSecondEntity Second { get; set; } = null!;
}

public sealed class DeepSecondEntity
{
	public List<DeepThirdEntity> Third { get; set; } = [];
}

public sealed class DeepThirdEntity
{
	public string Something { get; set; } = string.Empty;
}

public sealed class DeepKeyedRootEntity
{
	public DeepKeyedFirstEntity First { get; set; } = null!;
}

public sealed class DeepKeyedFirstEntity
{
	public DeepKeyedSecondEntity Second { get; set; } = null!;
}

public sealed class DeepKeyedSecondEntity
{
	public List<DeepKeyedThirdEntity> Third { get; set; } = [];
}

public sealed class DeepKeyedThirdEntity
{
	public int Id { get; set; }
	public string Something { get; set; } = string.Empty;
}

public sealed class CircularBlogEntity
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public List<CircularPostEntity> Posts { get; set; } = [];
}

public sealed class CircularPostEntity
{
	public int Id { get; set; }
	public string Title { get; set; } = string.Empty;
	public CircularBlogEntity? Blog { get; set; }
}

public sealed class CircularOrderEntity
{
	public int Id { get; set; }
	public CircularCustomerEntity Customer { get; set; } = null!;
}

public sealed class CircularCustomerEntity
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public CircularOrderEntity? PreferredOrder { get; set; }
}

public sealed class CircularOnlyContainerEntity
{
	public List<CircularOnlyItemEntity> Items { get; set; } = [];
}

public sealed class CircularOnlyItemEntity
{
	public CircularOnlyContainerEntity? Owner { get; set; }
}

[AuditProvider]
internal sealed partial class DeepPathAuditProvider
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(DeepRootEntity entity);
}

[AuditProvider]
internal sealed partial class DeepKeyedPathAuditProvider
{
	[AuditCollectionKey("First.Second.Third", nameof(DeepKeyedThirdEntity.Id))]
	public partial IEnumerable<PropertyValue> GetPropertyValues(DeepKeyedRootEntity entity);
}

[AuditProvider]
internal sealed partial class CircularBlogAuditProvider
{
	[AuditCollectionKey(nameof(entity.Posts), nameof(CircularPostEntity.Id))]
	public partial IEnumerable<PropertyValue> GetPropertyValues(CircularBlogEntity entity);
}

[AuditProvider]
internal sealed partial class CircularOrderAuditProvider
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(CircularOrderEntity entity);
}

[AuditProvider]
internal sealed partial class CircularOnlyContainerAuditProvider
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(CircularOnlyContainerEntity entity);
}

public class GeneratedDepthAuditTests
{
	[Fact]
	public void GetChanges_tracks_deep_nested_collection_paths_for_generated_providers()
	{
		var audit = new Audit();
		audit.RegisterProvider<DeepPathAuditProvider>();

		DeepRootEntity entity = new()
		{
			First = new DeepFirstEntity
			{
				Second = new DeepSecondEntity
				{
					Third =
					[
						new DeepThirdEntity { Something = "before" }
					]
				}
			}
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.First.Second.Third[0].Something = "after";

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("First.Second.Third[0].Something", changes[0].Path);
		Assert.Equal("before", changes[0].OldValue);
		Assert.Equal("after", changes[0].NewValue);
	}

	[Fact]
	public void GetChanges_tracks_deep_nested_keyed_collection_paths_for_generated_providers()
	{
		var audit = new Audit();
		audit.RegisterProvider<DeepKeyedPathAuditProvider>();

		DeepKeyedRootEntity entity = new()
		{
			First = new DeepKeyedFirstEntity
			{
				Second = new DeepKeyedSecondEntity
				{
					Third =
					[
						new DeepKeyedThirdEntity { Id = 41, Something = "before-41" },
						new DeepKeyedThirdEntity { Id = 42, Something = "before-42" }
					]
				}
			}
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.First.Second.Third[1].Something = "after-42";

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("First.Second.Third[42].Something", changes[0].Path);
		Assert.Equal("before-42", changes[0].OldValue);
		Assert.Equal("after-42", changes[0].NewValue);
	}

	[Fact]
	public void Generated_provider_skips_circular_navigation_paths()
	{
		CircularBlogEntity entity = new()
		{
			Id = 1,
			Name = "Audit blog",
			Posts =
			[
				new CircularPostEntity { Id = 10, Title = "First post" },
				new CircularPostEntity { Id = 20, Title = "Second post" }
			]
		};

		foreach (var post in entity.Posts)
		{
			post.Blog = entity;
		}

		var provider = new CircularBlogAuditProvider();
		var values = provider.GetPropertyValues(entity).ToArray();

		Assert.Contains(values, value => value.Path == "Posts[10].Title" && Equals(value.Value, "First post"));
		Assert.Contains(values, value => value.Path == "Posts[20].Title" && Equals(value.Value, "Second post"));
		Assert.DoesNotContain(values, value => value.Path.StartsWith("Posts[10].Blog", StringComparison.Ordinal));
		Assert.DoesNotContain(values, value => value.Path.StartsWith("Posts[20].Blog", StringComparison.Ordinal));
	}

	[Fact]
	public void Generated_provider_skips_direct_circular_navigation_paths()
	{
		CircularOrderEntity entity = new()
		{
			Id = 7,
			Customer = new CircularCustomerEntity
			{
				Id = 11,
				Name = "Alice"
			}
		};

		entity.Customer.PreferredOrder = entity;

		var provider = new CircularOrderAuditProvider();
		var values = provider.GetPropertyValues(entity).ToArray();

		Assert.Contains(values, value => value.Path == "Customer.Name" && Equals(value.Value, "Alice"));
		Assert.DoesNotContain(values, value => value.Path.StartsWith("Customer.PreferredOrder", StringComparison.Ordinal));
	}

	[Fact]
	public void Generated_provider_does_not_emit_collection_item_object_for_circular_only_items()
	{
		CircularOnlyContainerEntity entity = new();
		entity.Items.Add(new CircularOnlyItemEntity { Owner = entity });

		var provider = new CircularOnlyContainerAuditProvider();
		var values = provider.GetPropertyValues(entity).ToArray();

		Assert.DoesNotContain(values, value => value.Path == "Items[0]");
		Assert.DoesNotContain(values, value => value.Path.StartsWith("Items[0].", StringComparison.Ordinal));
	}

	[Fact]
	public void GetChanges_tracks_changes_inside_circular_navigation_graphs()
	{
		var audit = new Audit();
		audit.RegisterProvider<CircularBlogAuditProvider>();

		CircularBlogEntity entity = new()
		{
			Id = 1,
			Name = "Audit blog",
			Posts =
			[
				new CircularPostEntity { Id = 10, Title = "First post" }
			]
		};

		entity.Posts[0].Blog = entity;

		var snapshot = audit.CreateSnapshot(entity);
		entity.Posts[0].Title = "Updated post";

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("Posts[10].Title", changes[0].Path);
		Assert.Equal("First post", changes[0].OldValue);
		Assert.Equal("Updated post", changes[0].NewValue);
	}
}