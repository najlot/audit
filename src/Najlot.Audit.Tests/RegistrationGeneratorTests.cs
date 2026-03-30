using Najlot.Audit.Attributes;

namespace Najlot.Audit.Tests;

internal sealed class CounterEntity
{
	public int Count { get; set; }
}

internal sealed class UserAuditEntity
{
	public int UserId { get; set; }
}

internal sealed class UnregisteredEntity
{
	public int Value { get; set; }
}

internal interface IUserNameLookup
{
	string GetUserName(int userId);
}

internal sealed class FakeUserNameLookup(Dictionary<int, string> userNames) : IUserNameLookup
{
	public string GetUserName(int userId)
	{
		return userNames[userId];
	}
}

[AuditProvider]
internal sealed partial class GeneratedCounterAuditProvider
{
	public static partial IEnumerable<PropertyValue> GetPropertyValues(CounterEntity entity);
}

[AuditProvider]
internal sealed class UserLookupAuditProvider(IUserNameLookup userNameLookup)
{
	public IEnumerable<PropertyValue> GetPropertyValues(UserAuditEntity entity)
	{
		yield return new PropertyValue(nameof(UserAuditEntity.UserId), entity.UserId);
		yield return new PropertyValue("UserName", userNameLookup.GetUserName(entity.UserId));
	}
}

[AuditProvider]
internal sealed partial class PrivateOnlyAuditProvider
{
	private static partial IEnumerable<PropertyValue> GetPropertyValues(UnregisteredEntity entity);
}

public class RegistrationGeneratorTests
{
	[Fact]
	public void Generated_registration_extension_registers_static_and_factory_backed_providers()
	{
		IAudit audit = new Audit();
		audit.RegisterFactory(type =>
		{
			if (type == typeof(UserLookupAuditProvider))
			{
				return new UserLookupAuditProvider(new FakeUserNameLookup(new Dictionary<int, string>
				{
					[7] = "Alice",
					[8] = "Bob"
				}));
			}

			return Activator.CreateInstance(type)!;
		});

		var result = audit.RegisterNajlotAuditTestsAuditProviders();
		Assert.Same(audit, result);

		var counter = new CounterEntity { Count = 10 };
		var counterSnapshot = audit.CreateSnapshot(counter);
		counter.Count = 11;

		var counterChange = counterSnapshot.GetChanges().Single();
		Assert.Equal(nameof(CounterEntity.Count), counterChange.Path);
		Assert.Equal(10, counterChange.OldValue);
		Assert.Equal(11, counterChange.NewValue);

		var user = new UserAuditEntity { UserId = 7 };
		var userSnapshot = audit.CreateSnapshot(user);
		user.UserId = 8;

		var userChanges = userSnapshot.GetChanges().ToList();
		Assert.Equal(2, userChanges.Count);
		Assert.Contains(userChanges, change => change.Path == nameof(UserAuditEntity.UserId));
		Assert.Contains(userChanges, change => change.Path == "UserName" && Equals(change.OldValue, "Alice") && Equals(change.NewValue, "Bob"));

		Assert.Throws<InvalidOperationException>(() => audit.CreateSnapshot(new UnregisteredEntity()));
	}
}