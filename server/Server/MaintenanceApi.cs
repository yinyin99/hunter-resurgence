// The announced downtime on the website's host, for the banner of the website and the launcher (docs/server.md#planned-downtime). The website's server reads it over SERVER_URL, the launcher on the public domain,
// so the reverse proxy routes /maintenance here (docs/deploy.md). Online only.
using System.Text.Json.Nodes;
using static Resurgence.Server.Replay;

namespace Resurgence.Server;

public static class MaintenanceApi
{
    public static void MapMaintenance(this WebApplication app, Game game)
    {
        var state = game.State!;
        if (!state.Online) return;
        app.MapGet("/maintenance", () =>
            {
                using var con = state.Store.Open();
                var body = Maintenance.Planned(con, (long)state.Clock()) is { } plan
                    ? new JsonObject { ["at"] = plan.At, ["minutes"] = plan.Minutes, ["note"] = plan.Note }
                    : new JsonObject();
                return new Reply(200, [("Content-Type", "application/json"), ("Cache-Control", "public, max-age=30"), ("X-Content-Type-Options", "nosniff")], Py.DumpBytes(body), "maintenance");
            })
            .RequireHost(game.Web).WithGroupName("game").WithTags("Maintenance (web_host)")
            .WithName("Maintenance").WithSummary("The planned downtime, if one is announced")
            .WithDescription("`{at, minutes, note}`: `at` is Unix seconds, `minutes` the expected length and `note` the operator's text (both null when not given); `{}` when none is announced or its time has passed. "
                             + "Sent with `Cache-Control: public, max-age=30`, so the banner shows within half a minute.")
            .Produces(200, contentType: "application/json");
    }
}
