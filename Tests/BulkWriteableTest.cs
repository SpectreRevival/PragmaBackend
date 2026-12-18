using System.Collections;
using System.Reflection;

using FluentAssertions;

using Model;
using Model.Persistence;

using Npgsql;

namespace Tests;

[TestClass]
public class BulkWriteableTest()
{
    public static IEnumerable<object[]> GetClassesToTest()
    {
        Type interfaceType = typeof(IBulkWriteable);
        List<Type> implementingTypes = interfaceType.Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .Where(t => t.GetInterfaces()
            .Any(i => i.Equals(interfaceType)))
            // memberships and invitations need their party to exist (foreign key); PartyMembershipTests and NotificationRoutingTests cover them
            .Where(t => t != typeof(PlayerParty) && t != typeof(PartyInvite))
            .ToList();
        foreach (Type implementingType in implementingTypes)
        {
            yield return new object[]
            {
                implementingType.AssemblyQualifiedName!
            };
        }
    }

    public static object? CreateArgument(Type t)
    {
        if (t == typeof(Guid))
        {
            return Guid.NewGuid();
        }

        if (t == typeof(int))
        {
            return Random.Shared.Next();
        }

        if (t == typeof(long))
        {
            return ((long)Random.Shared.Next() << 32) | (long)Random.Shared.Next();
        }

        if (t == typeof(double))
        {
            return Random.Shared.NextDouble();
        }

        if (t == typeof(float))
        {
            return (float)Random.Shared.NextDouble();
        }

        if (t == typeof(bool))
        {
            return Random.Shared.Next(2) == 0;
        }

        if (t == typeof(byte))
        {
            return (byte)Random.Shared.Next(256);
        }
        if (t == typeof(DateTimeOffset))
        {
            DateTimeOffset utcNow = DateTimeOffset.UtcNow;
            return utcNow.AddMinutes(Random.Shared.Next(0, 1440));
        }
        if (t == typeof(string))
        {
            byte[] bytes = new byte[16];
            Random.Shared.NextBytes(bytes);
            return Convert.ToBase64String(bytes);
        }
        if (t.IsEnum)
        {
            Array values = Enum.GetValues(t);
            return values.GetValue(Random.Shared.Next(values.Length));
        }

        if (t.IsValueType)
        {
            return CreateFromConstructor(t);
        }

        if (t.IsArray)
        {
            Type? elementType = t.GetElementType();
            if (elementType == typeof(PartyMember))
            {
                // a party needs a leader
                Array members = Array.CreateInstance(typeof(PartyMember), 1);
                members.SetValue(new PartyMember
                {
                    PlayerId = Guid.NewGuid(),
                    IsReady = (bool)CreateArgument(typeof(bool)),
                    IsLeader = true,
                    PreferredTeam = PartyTeam.Team1,
                    RankedModeUnlocked = (bool)CreateArgument(typeof(bool)),
                    PartyMemberVersion = (long)CreateArgument(typeof(long)),
                    Region = (string)CreateArgument(typeof(string))
                }, 0);
                return members;
            }
            Array arr = Array.CreateInstance(elementType, 3);
            for (int i = 0; i < arr.Length; i++)
            {
                arr.SetValue(CreateArgument(elementType), i);
            }

            return arr;
        }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            Type keyType = t.GenericTypeArguments[0];
            Type valueType = t.GenericTypeArguments[1];
            IDictionary? dict = (IDictionary)Activator.CreateInstance(t);
            for (int i = 0; i < Random.Shared.Next(5); i++)
            {
                object instKey = CreateArgument(keyType);
                object instValue = CreateArgument(valueType);
                dict.Add(instKey, instValue);
            }
            return dict;
        }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
        {
            IList? list = (IList)Activator.CreateInstance(t);
            Type elementType = t.GetGenericArguments()[0];

            int count = Random.Shared.Next(1, 4);
            for (int i = 0; i < count; i++)
            {
                list.Add(CreateArgument(elementType));
            }

            return list;
        }

        if (t.IsSealed)
        {
            ConstructorInfo? ctor = t.GetConstructor(Type.EmptyTypes);
            return ctor != null ? CreateFromConstructor(t) : null;
        }

        return CreateFromConstructor(t);
    }

    public static object CreateFromConstructor(Type classToConstruct)
    {
        ConstructorInfo ctor = classToConstruct.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        List<object> args = [];
        foreach (ParameterInfo param in ctor.GetParameters())
        {
            args.Add(CreateArgument(param.ParameterType));
        }
        object created = ctor.Invoke(args.ToArray());
        if (args.Count == 0)
        {
            // generated classes are filled in through their properties
            foreach (PropertyInfo property in classToConstruct.GetProperties().Where(p => p.SetMethod?.IsPublic == true))
            {
                property.SetValue(created, CreateArgument(property.PropertyType));
            }
        }
        return created;
    }

    public static string GetCustomTestName(MethodInfo methodInfo, object[] data)
    {
        if (data != null && data.Length > 0 && data[0] is string typeName)
        {
            string shortName = typeName.Split(',')[0].Split('.').Last();
            return $"{methodInfo.Name}_{shortName}";
        }
        return methodInfo.Name;
    }

    [TestMethod]
    [Retry(3)]
    [DynamicData(nameof(GetClassesToTest), DynamicDataDisplayName = nameof(GetCustomTestName))]
    public async Task TestDatabaseBinaryWriterClass(string syncableClassName)
    {
        Type syncableClass = Type.GetType(syncableClassName);
        object obj1 = CreateFromConstructor(syncableClass);
        object obj2 = CreateFromConstructor(syncableClass);
        object obj3 = CreateFromConstructor(syncableClass);
        MethodInfo? createWriterMethod = obj1.GetType().GetMethod("CreateBulkWriter", BindingFlags.Public | BindingFlags.Static,
            binder: null, types: [typeof(NpgsqlConnection)], modifiers: null);
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        using NpgsqlBinaryImporter writer = (NpgsqlBinaryImporter)createWriterMethod.Invoke(null, [connection]);
        MethodInfo? writeToWriterMethod = obj1.GetType().GetMethod("WriteToBulkWriter", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Task writeTask1 = (Task)writeToWriterMethod.Invoke(obj1, new object[] { writer });
        await writeTask1;
        Task writeTask2 = (Task)writeToWriterMethod.Invoke(obj2, new object[] { writer });
        await writeTask2;
        Task writeTask3 = (Task)writeToWriterMethod.Invoke(obj3, new object[] { writer });
        await writeTask3;
        await writer.CompleteAsync();

        MethodInfo? keyMethod = obj1.GetType().GetMethod("GetKey", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        object? key = keyMethod.Invoke(obj1, new object[] { });
        MethodInfo? fetchMethod = obj1.GetType().GetMethod("RetrieveFromDatabase", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        dynamic task = fetchMethod.Invoke(null, new object[] { key });
        dynamic fetched = await task;
        ((object)fetched).Should().BeEquivalentTo(obj1);
        Assert.AreNotEqual(fetched, obj2);
        Assert.AreNotEqual(fetched, obj3);
    }
}