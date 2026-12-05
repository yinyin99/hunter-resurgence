using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Resurgence.Tests.WebTests;

/// <summary>Wraps a real (mock) service: records every call as <c>Name(arg, arg)</c> and forwards it, unless the test put an answer for that method name in <see cref="Replace"/>.</summary>
public class ServiceSpy<T> : DispatchProxy where T : class
{
    T inner = null!;
    public readonly List<string> Calls = [];
    /// <summary>The answer for a method (by name; a property getter is <c>get_Name</c>), given the call's arguments.</summary>
    public readonly Dictionary<string, Func<object?[], object?>> Replace = [];

    public static T Wrap(T inner, out ServiceSpy<T> spy)
    {
        var proxy = Create<T, ServiceSpy<T>>();
        spy = (ServiceSpy<T>)(object)proxy;
        spy.inner = inner;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        args ??= [];
        Func<object?[], object?>? answer;
        lock (Calls)
        {
            Calls.Add($"{method!.Name}({string.Join(", ", args)})");
            Replace.TryGetValue(method.Name, out answer);
        }
        if (answer is not null) return answer(args);
        try { return method.Invoke(inner, args); }
        catch (TargetInvocationException e) { ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }
}
