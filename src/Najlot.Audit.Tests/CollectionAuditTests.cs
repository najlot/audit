using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class CollectionChecklistEntity
{
	public int Id { get; set; }
	public string Text { get; set; } = string.Empty;
	public bool IsDone { get; set; }
}

public class CollectionTaskEntity
{
	public string Title { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;

	public List<CollectionChecklistEntity> Checklist { get; set; } = [];
}

public class UnkeyedCollectionTaskEntity
{
	public string Title { get; set; } = string.Empty;
	public List<CollectionChecklistEntity> Checklist { get; set; } = [];
}

public class PrimitiveCollectionEntity
{
	public List<string> Tags { get; set; } = [];
}

[AuditProvider]
internal partial class TaskCollectionAudit
{
	[AuditCollectionKey(nameof(entity.Checklist), nameof(CollectionChecklistEntity.Id))]
	public partial IEnumerable<PropertyValue> GetPropertyValues(CollectionTaskEntity entity);
}

[AuditProvider]
internal partial class UnkeyedTaskCollectionAudit
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(UnkeyedCollectionTaskEntity entity);
}

[AuditProvider]
internal partial class PrimitiveCollectionAudit
{
	public partial IEnumerable<PropertyValue> GetPropertyValues(PrimitiveCollectionEntity entity);
}

public class CollectionAuditTests
{
	[Fact]
	public void GetChanges_provides_collection_changes()
	{
		var audit = new Audit();
		audit.RegisterProvider<TaskCollectionAudit>();

		CollectionTaskEntity entity = new()
		{
			Title = "Test collections",
			Description = "We need to make sure we have collection audit",
			Checklist =
			[
				new CollectionChecklistEntity { Id = 1, Text = "Include collections", IsDone = false },
				new CollectionChecklistEntity { Id = 2, Text = "Specify the key to check", IsDone = false }
			]
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Checklist[0].IsDone = true;

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("Checklist[1].IsDone", changes[0].Path);
		Assert.Equal(true, changes[0].NewValue);
	}

	[Fact]
	public void GetChanges_provides_collection_add()
	{
		var audit = new Audit();
		audit.RegisterProvider<TaskCollectionAudit>();

		CollectionTaskEntity entity = new()
		{
			Title = "Test collections",
			Description = "We need to make sure we have collection audit",
			Checklist =
			[
				new CollectionChecklistEntity { Id = 1, Text = "Include collections", IsDone = false },
				new CollectionChecklistEntity { Id = 2, Text = "Specify the key to check", IsDone = false }
			]
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Checklist.Add(new CollectionChecklistEntity { Id = 3, Text = "Add new item", IsDone = false });

		var changes = snapshot.GetChanges().ToArray();
		Assert.Equal(3, changes.Length);
		Assert.Equal("Checklist[3].Id", changes[0].Path);
		Assert.Equal(3, changes[0].NewValue);
		Assert.Equal("Checklist[3].Text", changes[1].Path);
		Assert.Equal("Add new item", changes[1].NewValue);
		Assert.Equal("Checklist[3].IsDone", changes[2].Path);
		Assert.Equal(false, changes[2].NewValue);
	}

	[Fact]
	public void GetChanges_ignores_collection_row_movements()
	{
		var audit = new Audit();
		audit.RegisterProvider<TaskCollectionAudit>();

		CollectionTaskEntity entity = new()
		{
			Title = "Test collections",
			Description = "We need to make sure we have collection audit",
			Checklist =
			[
				new CollectionChecklistEntity { Id = 1, Text = "Include collections", IsDone = false },
				new CollectionChecklistEntity { Id = 2, Text = "Specify the key to check", IsDone = false }
			]
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Checklist.RemoveAt(0); // Remove item with Id 1 to add
		entity.Checklist.Add(new CollectionChecklistEntity { Id = 1, Text = "Include collections :)", IsDone = false });

		// We should have only one change for Text property, not for Id, because we are moving item with the same key
		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("Checklist[1].Text", changes[0].Path);
		Assert.Equal("Include collections :)", changes[0].NewValue);
	}

	[Fact]
	public void GetChanges_without_collection_key_uses_index_based_paths_for_object_items()
	{
		var audit = new Audit();
		audit.RegisterProvider<UnkeyedTaskCollectionAudit>();

		UnkeyedCollectionTaskEntity entity = new()
		{
			Title = "Index-based collection audit",
			Checklist =
			[
				new CollectionChecklistEntity { Id = 10, Text = "First item", IsDone = false },
				new CollectionChecklistEntity { Id = 20, Text = "Second item", IsDone = false }
			]
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Checklist[0].IsDone = true;

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("Checklist[0].IsDone", changes[0].Path);
		Assert.Equal(false, changes[0].OldValue);
		Assert.Equal(true, changes[0].NewValue);
	}

	[Fact]
	public void GetChanges_without_collection_key_tracks_primitive_collection_items_by_index()
	{
		var audit = new Audit();
		audit.RegisterProvider<PrimitiveCollectionAudit>();

		PrimitiveCollectionEntity entity = new()
		{
			Tags = ["one", "two"]
		};

		var snapshot = audit.CreateSnapshot(entity);
		entity.Tags[1] = "changed";

		var changes = snapshot.GetChanges().ToArray();
		Assert.Single(changes);
		Assert.Equal("Tags[1]", changes[0].Path);
		Assert.Equal("two", changes[0].OldValue);
		Assert.Equal("changed", changes[0].NewValue);
	}
}