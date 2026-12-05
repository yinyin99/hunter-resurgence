using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.Logging;
using Resurgence.Web;

namespace Resurgence.Tests.WebTests;

/// <summary>The browser behind a circuit is named in the journal only while that circuit lives (#450).</summary>
public class ClientAgentCircuitTests
{
    const string CircuitHost = "Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost";

    sealed class Lines : ILogger
    {
        public List<string> Written { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Written.Add(formatter(state, exception));
    }

    /// <summary>A circuit with the given id: the framework builds them only for a connected browser, so this fills the two private fields its <c>Id</c> reads.</summary>
    static Circuit CircuitOf(string id)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var assembly = typeof(Circuit).Assembly;
        var host = RuntimeHelpers.GetUninitializedObject(assembly.GetType(CircuitHost)!);
        var circuitId = RuntimeHelpers.GetUninitializedObject(assembly.GetType("Microsoft.AspNetCore.Components.Server.Circuits.CircuitId")!);
        circuitId.GetType().GetField("<Id>k__BackingField", Any)!.SetValue(circuitId, id);
        host.GetType().GetField("<CircuitId>k__BackingField", Any)!.SetValue(host, circuitId);
        var circuit = RuntimeHelpers.GetUninitializedObject(typeof(Circuit));
        typeof(Circuit).GetField("_circuitHost", Any)!.SetValue(circuit, host);
        return (Circuit)circuit;
    }

    static void RenderFailure(ILogger watch, string circuit) =>
        watch.Log(LogLevel.Error, 111, new KeyValuePair<string, object?>[] { new("CircuitId", circuit) }, new AggregateException(new InvalidOperationException("TypeError: bad")), (_, _) => "");

    [Fact]
    public async Task AnOpenCircuitsBrowserIsNamedAndAClosedOnesIsNot()
    {
        var agents = new ClientAgents { Out = new Lines() };
        var output = (Lines)agents.Out!;
        var watch = agents.CreateLogger(CircuitHost);
        var handler = new ClientAgentHandler(agents, new ClientAgents.Client { Agent = "Agent/1.0" });
        var circuit = CircuitOf("c1");

        await handler.OnCircuitOpenedAsync(circuit, TestContext.Current.CancellationToken);
        RenderFailure(watch, "c1");
        await handler.OnCircuitClosedAsync(circuit, TestContext.Current.CancellationToken);
        RenderFailure(watch, "c1");

        Assert.EndsWith("user agent: Agent/1.0", Assert.Single(output.Written));
    }

    [Fact]
    public void TheWatchedCircuitHostHasNoScopeAndTheProviderCanBeDisposed()
    {
        using var agents = new ClientAgents();

        Assert.Null(agents.CreateLogger(CircuitHost).BeginScope("scope"));
    }
}
