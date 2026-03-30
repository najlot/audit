using BenchmarkDotNet.Attributes;
using Najlot.Audit.Attributes;

namespace Najlot.Audit.Benchmarks;

[MemoryDiagnoser]
[Config(typeof(BenchmarksConfig))]
public class AuditRuntimeBenchmarks
{
	private Audit delegateAudit = null!;
	private Audit staticProviderAudit = null!;
	private Audit collectionAudit = null!;

	private BenchmarkUserEntity snapshotUserEntity = null!;
	private BenchmarkTaskEntity snapshotTaskEntity = null!;

	private AuditSnapshot<BenchmarkUserEntity> latestUserSnapshot;
	private AuditSnapshot<BenchmarkTaskEntity> latestTaskSnapshot;
	private AuditSnapshot<BenchmarkUserEntity> changedUserSnapshot;
	private AuditSnapshot<BenchmarkTaskEntity> changedTaskSnapshot;

	[Params(10, 100)]
	public int ChecklistSize { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		delegateAudit = new Audit();
		delegateAudit.Register<BenchmarkUserEntity>(BenchmarkProviders.GetUserPropertyValues);

		staticProviderAudit = new Audit();
		staticProviderAudit.RegisterProvider<BenchmarkUserProvider>();

		collectionAudit = new Audit();
		collectionAudit.Register<BenchmarkTaskEntity>(BenchmarkProviders.GetTaskPropertyValues);

		snapshotUserEntity = CreateUserEntity();
		snapshotTaskEntity = CreateTaskEntity(ChecklistSize);
	}

	[IterationSetup(Target = nameof(GetChangesForScalarMutation))]
	public void SetupScalarChangeBenchmark()
	{
		var entity = CreateUserEntity();
		changedUserSnapshot = staticProviderAudit.CreateSnapshot(entity);
		entity.Age++;
	}

	[IterationSetup(Target = nameof(GetChangesForCollectionMutation))]
	public void SetupCollectionChangeBenchmark()
	{
		var entity = CreateTaskEntity(ChecklistSize);
		changedTaskSnapshot = collectionAudit.CreateSnapshot(entity);
		entity.Checklist[^1].IsDone = true;
		entity.Checklist.Add(new BenchmarkChecklistEntity
		{
			Id = ChecklistSize + 1,
			Text = $"Checklist item {ChecklistSize + 1}",
			IsDone = false
		});
	}

	[Benchmark(Baseline = true, Description = "Register delegate provider")]
	public Audit RegisterDelegateProvider()
	{
		var audit = new Audit();
		audit.Register<BenchmarkUserEntity>(BenchmarkProviders.GetUserPropertyValues);
		return audit;
	}

	[Benchmark(Description = "Register static provider via reflection")]
	public Audit RegisterStaticProvider()
	{
		var audit = new Audit();
		audit.RegisterProvider<BenchmarkUserProvider>();
		return audit;
	}

	[Benchmark(Description = "Register instance provider via reflection")]
	public Audit RegisterInstanceProvider()
	{
		var audit = new Audit();
		audit.RegisterProvider<BenchmarkOrderProvider>();
		return audit;
	}

	[Benchmark(Description = "Create snapshot for scalar entity")]
	public void CreateSnapshotForScalarEntity()
	{
		latestUserSnapshot = staticProviderAudit.CreateSnapshot(snapshotUserEntity);
	}

	[Benchmark(Description = "Create snapshot for collection entity")]
	public void CreateSnapshotForCollectionEntity()
	{
		latestTaskSnapshot = collectionAudit.CreateSnapshot(snapshotTaskEntity);
	}

	[Benchmark(Description = "Enumerate scalar changes")]
	public int GetChangesForScalarMutation()
	{
		return changedUserSnapshot.GetChanges().Count();
	}

	[Benchmark(Description = "Enumerate collection changes")]
	public int GetChangesForCollectionMutation()
	{
		return changedTaskSnapshot.GetChanges().Count();
	}

	private static BenchmarkUserEntity CreateUserEntity()
	{
		return new BenchmarkUserEntity
		{
			Id = Guid.Parse("8a1555ca-7c28-4cac-a03d-956b1d10d908"),
			Name = "Max Mustermann",
			Age = 30
		};
	}

	private static BenchmarkTaskEntity CreateTaskEntity(int checklistSize)
	{
		var checklist = new List<BenchmarkChecklistEntity>(checklistSize);
		for (var index = 1; index <= checklistSize; index++)
		{
			checklist.Add(new BenchmarkChecklistEntity
			{
				Id = index,
				Text = $"Checklist item {index}",
				IsDone = false
			});
		}

		return new BenchmarkTaskEntity
		{
			Title = "Audit collections",
			Description = "Measures snapshot creation and diff enumeration.",
			Checklist = checklist
		};
	}
}

internal static class BenchmarkProviders
{
	public static IEnumerable<PropertyValue> GetUserPropertyValues(BenchmarkUserEntity entity)
	{
		yield return new PropertyValue(nameof(BenchmarkUserEntity.Id), entity.Id);
		yield return new PropertyValue(nameof(BenchmarkUserEntity.Name), entity.Name);
		yield return new PropertyValue(nameof(BenchmarkUserEntity.Age), entity.Age);
	}

	public static IEnumerable<PropertyValue> GetTaskPropertyValues(BenchmarkTaskEntity entity)
	{
		yield return new PropertyValue(nameof(BenchmarkTaskEntity.Title), entity.Title);
		yield return new PropertyValue(nameof(BenchmarkTaskEntity.Description), entity.Description);

		foreach (var item in entity.Checklist)
		{
			var pathPrefix = $"Checklist[{item.Id}]";
			yield return new PropertyValue($"{pathPrefix}.{nameof(BenchmarkChecklistEntity.Id)}", item.Id);
			yield return new PropertyValue($"{pathPrefix}.{nameof(BenchmarkChecklistEntity.Text)}", item.Text);
			yield return new PropertyValue($"{pathPrefix}.{nameof(BenchmarkChecklistEntity.IsDone)}", item.IsDone);
		}
	}
}

[AuditProvider]
internal sealed class BenchmarkUserProvider
{
	public static IEnumerable<PropertyValue> GetPropertyValues(BenchmarkUserEntity entity)
	{
		return BenchmarkProviders.GetUserPropertyValues(entity);
	}
}

[AuditProvider]
internal sealed class BenchmarkOrderProvider
{
	public IEnumerable<PropertyValue> GetPropertyValues(BenchmarkOrderEntity entity)
	{
		yield return new PropertyValue(nameof(BenchmarkOrderEntity.Id), entity.Id);
		yield return new PropertyValue(nameof(BenchmarkOrderEntity.Total), entity.Total);
		yield return new PropertyValue(nameof(BenchmarkOrderEntity.Currency), entity.Currency);
	}
}

internal sealed class BenchmarkUserEntity
{
	public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public int Age { get; set; }
}

internal sealed class BenchmarkOrderEntity
{
	public Guid Id { get; set; }
	public decimal Total { get; set; }
	public string Currency { get; set; } = string.Empty;
}

internal sealed class BenchmarkTaskEntity
{
	public string Title { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;
	public List<BenchmarkChecklistEntity> Checklist { get; set; } = [];
}

internal sealed class BenchmarkChecklistEntity
{
	public int Id { get; set; }
	public string Text { get; set; } = string.Empty;
	public bool IsDone { get; set; }
}