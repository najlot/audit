using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

public class FactoryAuditTests
{
	[Fact]
	public void RegisterProvider_throws_without_factory_for_provider_with_constructor_dependencies()
	{
		var audit = new Audit();

		Assert.Throws<MissingMethodException>(() => audit.RegisterProvider<LookupAuditProvider>());
	}

	[Fact]
	public void RegisterProvider_uses_factory_for_provider_with_constructor_dependencies()
	{
		var audit = new Audit();
		audit.RegisterFactory(type =>
		{
			if (type == typeof(LookupAuditProvider))
			{
				return new LookupAuditProvider(new FakeUserNameLookup(new Dictionary<int, string>
				{
					[1] = "Max Mustermann",
					[2] = "Erika Musterfrau"
				}));
			}

			return Activator.CreateInstance(type)!;
		});

		audit.RegisterProvider<LookupAuditProvider>();

		var entity = new UserIdEntity { UserId = 1 };
		var snapshot = audit.CreateSnapshot(entity);
		entity.UserId = 2;

		var changes = snapshot.GetChanges().ToList();
		Assert.Equal(2, changes.Count);

		var idChange = changes.Single(change => change.Path == nameof(UserIdEntity.UserId));
		Assert.Equal(1, idChange.OldValue);
		Assert.Equal(2, idChange.NewValue);

		var userNameChange = changes.Single(change => change.Path == "UserName");
		Assert.Equal("Max Mustermann", userNameChange.OldValue);
		Assert.Equal("Erika Musterfrau", userNameChange.NewValue);
	}

	[Fact]
	public void RegisterFactory_uses_default_constructor_when_always_use_factory_is_false()
	{
		AlwaysFactoryAuditProvider.CreationMode = null;

		var audit = new Audit();
		audit.RegisterFactory(type =>
		{
			if (type == typeof(AlwaysFactoryAuditProvider))
			{
				return AlwaysFactoryAuditProvider.CreateFromFactory();
			}

			return Activator.CreateInstance(type)!;
		});

		audit.RegisterProvider<AlwaysFactoryAuditProvider>();

		Assert.Equal("ctor", AlwaysFactoryAuditProvider.CreationMode);
	}

	[Fact]
	public void RegisterFactory_can_force_factory_even_when_default_constructor_exists()
	{
		AlwaysFactoryAuditProvider.CreationMode = null;

		var audit = new Audit();
		audit.RegisterFactory(type =>
		{
			if (type == typeof(AlwaysFactoryAuditProvider))
			{
				return AlwaysFactoryAuditProvider.CreateFromFactory();
			}

			return Activator.CreateInstance(type)!;
		}, alwaysUseFactory: true);

		audit.RegisterProvider<AlwaysFactoryAuditProvider>();

		Assert.Equal("factory", AlwaysFactoryAuditProvider.CreationMode);
	}

	private sealed class UserIdEntity
	{
		public int UserId { get; set; }
	}

	private interface IUserNameLookup
	{
		string GetUserName(int userId);
	}

	private sealed class FakeUserNameLookup(Dictionary<int, string> userNames) : IUserNameLookup
	{
		public string GetUserName(int userId)
		{
			return userNames[userId];
		}
	}

	[AuditProvider]
	private sealed class LookupAuditProvider(IUserNameLookup userNameLookup)
	{
		public IEnumerable<PropertyValue> GetPropertyValues(UserIdEntity entity)
		{
			yield return new PropertyValue(nameof(UserIdEntity.UserId), entity.UserId);
			yield return new PropertyValue("UserName", userNameLookup.GetUserName(entity.UserId));
		}
	}

	[AuditProvider]
	private sealed class AlwaysFactoryAuditProvider
	{
		public static string? CreationMode { get; set; }

		public AlwaysFactoryAuditProvider()
		{
			CreationMode = "ctor";
		}

		private AlwaysFactoryAuditProvider(bool createdByFactory)
		{
			CreationMode = createdByFactory ? "factory" : "ctor";
		}

		public static AlwaysFactoryAuditProvider CreateFromFactory()
		{
			return new AlwaysFactoryAuditProvider(createdByFactory: true);
		}

		public IEnumerable<PropertyValue> GetPropertyValues(UserIdEntity entity)
		{
			yield return new PropertyValue(nameof(UserIdEntity.UserId), entity.UserId);
		}
	}
}