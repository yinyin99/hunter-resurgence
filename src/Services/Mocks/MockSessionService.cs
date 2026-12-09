namespace Resurgence.Services.Mocks;

/// <param name="mock">The development state, read when asked (the page reads it after this service is made): "membership" gives the signed-in player a membership, "discord:linked" a linked Discord account with 7080 hunterscore, "discord:veteran" one with 25000, "licence:owned", "licence:not_owned" and "licence:unknown" the server's Steam licence check result (<see cref="Session.SteamLicence"/>; the mock launcher has no game then).
/// Signing in is instant (the player the mock starts with); "signin:browser" and "signin:browser-failed" sign out and make it the launcher's browser sign-in: it waits until cancelled, with a sample address to copy (and, for browser-failed, a browser that could not be opened).
/// The mock server has Linked Roles on, with the default Veteran threshold of 20000.</param>
public sealed class MockSessionService(Func<string?>? mock = null) : ISessionService
{
    Session? session = new("Hunter01", 74);

    public event Action? Changed;

    public string? DiscordLinkUrl => "/discord/link";

    CancellationTokenSource? waiting;

    public string? BrowserSignInUrl => waiting is null ? null : "https://server.example/auth/app/start?challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&port=51234&state=Yb2fYqM9jPq3aWqH1ZxT4g";

    public bool BrowserOpenFailed => waiting is not null && mock?.Invoke() == "signin:browser-failed";

    public async Task<Result> SignInWithBrowserAsync()
    {
        if (mock?.Invoke() is not ("signin:browser" or "signin:browser-failed"))
        {
            session = new("Hunter01", 74);
            Changed?.Invoke();
            return Result.Success;
        }
        waiting?.Cancel();
        var mine = waiting = new CancellationTokenSource();
        try { await Task.Delay(Timeout.Infinite, mine.Token); }
        catch (OperationCanceledException) { }
        if (waiting == mine) waiting = null;
        return new Result(false);
    }

    public void CancelBrowserSignIn() => waiting?.Cancel();

    public Task<Session?> CurrentAsync() => Task.FromResult(session is { Handle.Length: > 0 } ? session with { Membership = mock?.Invoke() == "membership", SteamLicence = mock?.Invoke() is { } m && m.StartsWith("licence:") ? m[8..] : null } with { DiscordLinked = mock?.Invoke() is "discord:linked" or "discord:veteran", DiscordVeteranAt = 20000 } with { HunterScore = mock?.Invoke() switch { "discord:linked" => 7080, "discord:veteran" => 25000, _ => session.HunterScore } } : session);

    // the mock account has accepted; development hook ?mock=eula (HostMode) takes the acceptance back
    bool licenseAccepted = true;

    public void RequireLicense() => licenseAccepted = false;

    public Task<bool> LicenseAcceptedAsync() => Task.FromResult(licenseAccepted);

    public Task AcceptLicenseAsync()
    {
        licenseAccepted = true;
        return Task.CompletedTask;
    }

    /// <summary>An account that has not picked its username yet (mock session:signup): the start sends it to the username step.</summary>
    public void SignUp()
    {
        session = new("", 0);
        Changed?.Invoke();
    }

    public Task SignOutAsync()
    {
        session = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>A name that starts with "race" is taken by someone else just before it is saved.</summary>
    public Task<Result> SetHandleAsync(string handle)
    {
        if (handle.StartsWith("race", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(Result.Fail("Signup.P1.Taken"));
        session = new(handle, 0);
        Changed?.Invoke();
        return Task.FromResult(Result.Success);
    }

    public async Task<StartOutcome> StartAsync()
    {
        await Task.Delay(1200);
        return session is null ? StartOutcome.LoggedOut : session.Handle.Length == 0 ? StartOutcome.NeedsSignup : StartOutcome.LoggedIn;
    }
}
