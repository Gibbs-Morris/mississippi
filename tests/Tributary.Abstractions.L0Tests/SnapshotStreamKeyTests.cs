using System;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using Orleans;
using Orleans.Serialization;


namespace Mississippi.Tributary.Abstractions.L0Tests;

/// <summary>
///     Tests for <see cref="SnapshotStreamKey" />.
/// </summary>
public sealed class SnapshotStreamKeyTests
{
    /// <summary>
    ///     Ensures the constructor enforces maximum length.
    /// </summary>
    [Fact]
    public void ConstructorEnforcesMaxLength()
    {
        // Sum of lengths plus three separators must not exceed 4192; exceed by one to trigger.
        const string brookName = "brook";
        string snapshotStorageName = new('a', 2100);
        string entityId = new('b', 2100);
        const string reducersHash = "h";
        Assert.Throws<ArgumentException>(() => new SnapshotStreamKey(
            brookName,
            snapshotStorageName,
            entityId,
            reducersHash));
    }

    /// <summary>
    ///     Ensures null components are rejected.
    /// </summary>
    /// <param name="brookName">Brook name identifier.</param>
    /// <param name="snapshotStorageName">Snapshot storage name identifier.</param>
    /// <param name="entityId">Entity instance identifier.</param>
    /// <param name="reducersHash">Reducers hash value.</param>
    [Theory]
    [InlineData(null, "proj", "id", "h")]
    [InlineData("brook", null, "id", "h")]
    [InlineData("brook", "proj", null, "h")]
    [InlineData("brook", "proj", "id", null)]
    public void ConstructorNullThrows(
        string? brookName,
        string? snapshotStorageName,
        string? entityId,
        string? reducersHash
    )
    {
        Assert.Throws<ArgumentNullException>(() => new SnapshotStreamKey(
            brookName!,
            snapshotStorageName!,
            entityId!,
            reducersHash!));
    }

    /// <summary>
    ///     Ensures separator characters are rejected.
    /// </summary>
    [Fact]
    public void ConstructorRejectsSeparator()
    {
        Assert.Throws<ArgumentException>(() => new SnapshotStreamKey("br|ook", "proj", "id", "hash"));
        Assert.Throws<ArgumentException>(() => new SnapshotStreamKey("brook", "p|roj", "id", "hash"));
        Assert.Throws<ArgumentException>(() => new SnapshotStreamKey("brook", "proj", "i|d", "hash"));
        Assert.Throws<ArgumentException>(() => new SnapshotStreamKey("brook", "proj", "id", "h|ash"));
    }

    /// <summary>
    ///     Ensures the constructor stores all components.
    /// </summary>
    [Fact]
    public void ConstructorStoresComponents()
    {
        SnapshotStreamKey key = new("TEST.BROOK", "proj", "id", "hash");
        Assert.Equal("TEST.BROOK", key.BrookName);
        Assert.Equal("proj", key.SnapshotStorageName);
        Assert.Equal("id", key.EntityId);
        Assert.Equal("hash", key.ReducersHash);
        Assert.Equal("TEST.BROOK|proj|id|hash", key.ToString());
    }

    /// <summary>Verify the components and text of a zero-initialized key.</summary>
    [Fact]
    public void DefaultKeyHasEmptyComponents()
    {
        SnapshotStreamKey key = default;
        Assert.Equal(string.Empty, key.BrookName);
        Assert.Equal(string.Empty, key.SnapshotStorageName);
        Assert.Equal(string.Empty, key.EntityId);
        Assert.Equal(string.Empty, key.ReducersHash);
        Assert.Equal("|||", key.ToString());
        Assert.Equal(key, SnapshotStreamKey.FromString(key.ToString()));
    }

    /// <summary>Changing any component changes the key, even when only the case differs.</summary>
    [Fact]
    public void EqualityIncludesEveryComponent()
    {
        SnapshotStreamKey key = new("brook", "snapshot", "entity", "hash");
        Assert.NotEqual(key, new("BROOK", "snapshot", "entity", "hash"));
        Assert.NotEqual(key, new("brook", "SNAPSHOT", "entity", "hash"));
        Assert.NotEqual(key, new("brook", "snapshot", "ENTITY", "hash"));
        Assert.NotEqual(key, new("brook", "snapshot", "entity", "HASH"));
    }

    /// <summary>
    ///     Verifies the static conversion helper returns the composite string.
    /// </summary>
    [Fact]
    public void FromStreamKeyReturnsCompositeString()
    {
        SnapshotStreamKey key = new("TEST.BROOK", "type", "id", "hash");
        string composite = SnapshotStreamKey.FromStreamKey(key);
        Assert.Equal("TEST.BROOK|type|id|hash", composite);
    }

    /// <summary>
    ///     Ensures malformed composites throw.
    /// </summary>
    [Fact]
    public void FromStringBadFormatThrows()
    {
        Assert.Throws<FormatException>(() => SnapshotStreamKey.FromString("too|few|parts"));
        Assert.Throws<FormatException>(() => SnapshotStreamKey.FromString("too|many|parts|extra|five"));
    }

    /// <summary>
    ///     Ensures null composites throw.
    /// </summary>
    [Fact]
    public void FromStringNullThrows()
    {
        Assert.Throws<ArgumentNullException>(() => SnapshotStreamKey.FromString(null!));
    }

    /// <summary>
    ///     Ensures valid composites parse correctly.
    /// </summary>
    [Fact]
    public void FromStringParsesComposite()
    {
        SnapshotStreamKey key = SnapshotStreamKey.FromString("brook|type|id|hash");
        Assert.Equal("brook", key.BrookName);
        Assert.Equal("type", key.SnapshotStorageName);
        Assert.Equal("id", key.EntityId);
        Assert.Equal("hash", key.ReducersHash);
    }

    /// <summary>
    ///     Confirms implicit conversions round-trip correctly.
    /// </summary>
    [Fact]
    public void ImplicitConversionsWork()
    {
        SnapshotStreamKey key = new("TEST.BROOK", "type", "id", "hash");
        string composite = key;
        Assert.Equal("TEST.BROOK|type|id|hash", composite);
        SnapshotStreamKey parsed = "TEST.BROOK|type|id|hash";
        Assert.Equal(key, parsed);
    }

    /// <summary>Verify Orleans member IDs and round-trip default and constructed keys.</summary>
    [Fact]
    public void SerializationPreservesKeyIdentity()
    {
        Type type = typeof(SnapshotStreamKey);
        Assert.Equal(type.FullName, type.GetCustomAttribute<AliasAttribute>()?.Alias);
        Assert.All(type.GetProperties(), property => Assert.False(property.CanWrite));
        Assert.Equal(0U, type.GetProperty(nameof(SnapshotStreamKey.BrookName))!.GetCustomAttribute<IdAttribute>()?.Id);
        Assert.Equal(
            1U,
            type.GetProperty(nameof(SnapshotStreamKey.SnapshotStorageName))!.GetCustomAttribute<IdAttribute>()?.Id);
        Assert.Equal(2U, type.GetProperty(nameof(SnapshotStreamKey.EntityId))!.GetCustomAttribute<IdAttribute>()?.Id);
        Assert.Equal(
            3U,
            type.GetProperty(nameof(SnapshotStreamKey.ReducersHash))!.GetCustomAttribute<IdAttribute>()?.Id);
        ServiceCollection services = new();
        services.AddSerializer(builder => builder.AddAssembly(type.Assembly));
        using ServiceProvider provider = services.BuildServiceProvider();
        Serializer serializer = provider.GetRequiredService<Serializer>();
        SnapshotStreamKey[] keys = [default, new("brook", "snapshot", "entity", "hash")];
        foreach (SnapshotStreamKey original in keys)
        {
            SnapshotStreamKey restored =
                serializer.Deserialize<SnapshotStreamKey>(serializer.SerializeToArray(original));
            Assert.Equal(original, restored);
            Assert.Equal(original.GetHashCode(), restored.GetHashCode());
            Assert.Equal(original.ToString(), restored.ToString());
        }
    }
}