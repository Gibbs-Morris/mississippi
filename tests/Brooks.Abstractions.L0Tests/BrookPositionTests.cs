using System;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using Orleans;
using Orleans.Serialization;


namespace Mississippi.Brooks.Abstractions.L0Tests;

/// <summary>
///     Tests for <see cref="BrookPosition" /> conversion helpers.
/// </summary>
public sealed class BrookPositionTests
{
    /// <summary>
    ///     Construction with a value less than -1 should throw.
    /// </summary>
    [Fact]
    public void ConstructorLessThanMinusOneThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BrookPosition(-2));
    }

    /// <summary>
    ///     The parameterless constructor creates the NotSet position at minus one.
    /// </summary>
    [Fact]
    public void DefaultAndComparisonSemantics()
    {
        BrookPosition defaultPos = new();
        Assert.True(defaultPos.NotSet);
        Assert.Equal(-1, defaultPos.Value);
        BrookPosition newer = new(10);
        BrookPosition older = new(5);
        Assert.True(newer.IsNewerThan(older));
        Assert.False(older.IsNewerThan(newer));
    }

    /// <summary>
    ///     FromLong/FromInt64 and conversion helpers should preserve value.
    /// </summary>
    [Fact]
    public void FromAndToConversionsPreserveValue()
    {
        BrookPosition pFromLong = BrookPosition.FromLong(15);
        Assert.Equal(15, pFromLong.Value);
        BrookPosition pFromInt64 = BrookPosition.FromInt64(20);
        Assert.Equal(20, pFromInt64.Value);
        long asLong = pFromLong;
        Assert.Equal(15L, asLong);
        Assert.Equal(20L, pFromInt64.ToLong());
        Assert.Equal(20L, pFromInt64.ToInt64());
    }

    /// <summary>
    ///     Implicit conversions to and from long should preserve value.
    /// </summary>
    [Fact]
    public void ImplicitConversionsPreserveValue()
    {
        BrookPosition implicitFrom = 7;
        Assert.Equal(7, implicitFrom.Value);
        long asLong = implicitFrom;
        Assert.Equal(7L, asLong);
    }

    /// <summary>
    ///     Positions with identical values should not treat either side as newer.
    /// </summary>
    [Fact]
    public void IsNewerThanReturnsFalseWhenValuesEqual()
    {
        BrookPosition left = new(42);
        BrookPosition right = new(42);
        Assert.False(left.IsNewerThan(right));
        Assert.False(right.IsNewerThan(left));
    }

    /// <summary>Verify Orleans member IDs and round-trip zero, NotSet and positive positions.</summary>
    [Fact]
    public void SerializationPreservesPositions()
    {
        Type type = typeof(BrookPosition);
        Assert.Equal(type.FullName, type.GetCustomAttribute<AliasAttribute>()?.Alias);
        Assert.All(type.GetProperties(), property => Assert.False(property.CanWrite));
        Assert.Equal(0U, type.GetProperty(nameof(BrookPosition.Value))!.GetCustomAttribute<IdAttribute>()?.Id);
        ServiceCollection services = new();
        services.AddSerializer(builder => builder.AddAssembly(type.Assembly));
        using ServiceProvider provider = services.BuildServiceProvider();
        Serializer serializer = provider.GetRequiredService<Serializer>();
        BrookPosition[] positions = [default, new(), new(42)];
        foreach (BrookPosition original in positions)
        {
            BrookPosition restored = serializer.Deserialize<BrookPosition>(serializer.SerializeToArray(original));
            Assert.Equal(original, restored);
            Assert.Equal(original.NotSet, restored.NotSet);
        }
    }

    /// <summary>
    ///     Zero-initialized positions identify position zero, while construction creates the NotSet sentinel.
    /// </summary>
    [Fact]
    public void ZeroInitializedPositionIsSetAtZero()
    {
        BrookPosition zero = default;
        Assert.Equal(0, zero.Value);
        Assert.False(zero.NotSet);
        Assert.Equal(new(0), zero);
        Assert.Equal(0, (new BrookPosition[1])[0].Value);
        Assert.True(zero.IsNewerThan(new()));
    }
}