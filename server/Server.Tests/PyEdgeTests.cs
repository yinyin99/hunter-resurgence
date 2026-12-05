using System.Text.Json;
using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

public class PyEdgeTests
{
    [Fact]
    public void DumpsEscapesTheControlCharactersLikePython()
    {
        Assert.Equal("\"a\\rb\\tc\\bd\\fe\\u0001\"", Py.Dumps(JsonValue.Create("a\rb\tc\bd\fe\u0001")));
    }

    [Fact]
    public void ClrNumbersAndCharsDumpAsTheirJsonKind()
    {
        Assert.Equal("[1.5, 2.5, \"x\"]", Py.Dumps(new JsonArray(JsonValue.Create(1.5f), JsonValue.Create(2.5m), JsonValue.Create('x'))));
        Assert.True(Py.IsFloat(JsonValue.Create(1.5f)));
        Assert.False(Py.IsFloat(JsonValue.Create(3)));
        Assert.False(Py.IsFloat(null));
    }

    [Fact]
    public void ConvertingAStringToANumberFailsAndABoolIsOneOrZero()
    {
        Assert.Equal(1, Py.L(JsonValue.Create(true)));
        Assert.Equal(0, Py.L(JsonValue.Create(false)));
        Assert.Equal(1.0, Py.D(JsonValue.Create(true)));
        Assert.Throws<InvalidCastException>(() => Py.L(JsonValue.Create("7")));
        Assert.Throws<InvalidCastException>(() => Py.D(JsonValue.Create("7")));
    }

    [Fact]
    public void AnIntegerTooBigForALongIsTruthyAndRefusedAsASqlParameter()
    {
        var big = JsonNode.Parse("123456789012345678901234567890");
        Assert.True(Py.Truthy(big));
        Assert.Throws<OverflowException>(() => Py.Sql(big));
        Assert.Equal(1.2345678901234568e29, Py.D(big));
    }

    [Fact]
    public void ListsAndObjectsCannotBeBoundToSql()
    {
        Assert.Throws<InvalidCastException>(() => Py.Sql(new JsonArray()));
        Assert.Throws<InvalidCastException>(() => Py.Sql(new JsonObject()));
        Assert.Throws<InvalidCastException>(() => Py.FromSql(new byte[] { 1 }));
        Assert.Equal(1L, Py.Sql(JsonValue.Create(true)));
        Assert.Equal(DBNull.Value, Py.Sql(null));
    }

    [Fact]
    public void EqualityNeverMixesNullObjectsAndScalars()
    {
        Assert.False(Py.Eq(null, JsonValue.Create(1)));
        Assert.False(Py.Eq(JsonValue.Create(1), null));
        Assert.False(Py.Eq(new JsonObject(), JsonValue.Create(1)));
        Assert.False(Py.Eq(new JsonArray(), new JsonObject()));
        Assert.True(Py.Eq(JsonValue.Create(true), JsonValue.Create(1)));
    }

    [Fact]
    public void ATruthyValueOfAnyKind()
    {
        Assert.False(Py.Truthy(null));
        Assert.False(Py.Truthy(JsonValue.Create(0)));
        Assert.False(Py.Truthy(JsonValue.Create(0.0)));
        Assert.False(Py.Truthy(JsonValue.Create("")));
        Assert.False(Py.Truthy(JsonValue.Create(false)));
        Assert.True(Py.Truthy(JsonNode.Parse("{\"a\": 1}")));
        Assert.False(Py.Truthy(new JsonArray()));
    }
}
