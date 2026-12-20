using System.Text.Json;
using System.Text.Json.Serialization;
using Nexus.Models;
using Nexus.Services;

// Localhost-only web front end for Nexus. All detection, asset-harvest and
// launching happens in Nexus.Core (the same code the WPF app uses) — the
// browser only renders. A browser alone cannot scan the PC or start .exe
// files; this server can, because it is a native process on this machine.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5099");
builder.Services.AddSingleton(new ConfigService());
builder.Services.AddSingleton(new LaunchService());

builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o =>
{
    o.SerializerOptions.WriteIndented = true;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var config = app.Services.GetRequiredService<ConfigService>();
var launch = app.Services.GetRequiredService<LaunchService>();
config.Load();
var (found, _) = config.DiscoverAndMerge();
Console.WriteLine($"[Nexus.Web] Detected {found} gacha launcher(s). Listening on http://localhost:5099");

static GameDto ToDto(ConfigService config, GameDefinition game)
{
    var setting = config.GetSetting(game);
    var option = game.GetOption(setting.SelectedOption);
    var art = config.ResolveAssetPath(game.Art);
    var logo = config.ResolveAssetPath(game.Logo);
    return new GameDto(
        game.Id, game.Name, game.Tagline, game.Accent, game.Detected, game.AssetSource,
        art is not null && File.Exists(art) ? $"/art/{game.Id}/art" : null,
        logo is not null && File.Exists(logo) ? $"/art/{game.Id}/logo" : null,
        game.Home,
        game.Options.Select(o => new OptionDto(o.Id, o.Label, o.Mode.ToString(), o.SteamAppId)).ToList(),
        setting.SelectedOption, setting.Strategy.ToString(),
        option is not null && LaunchService.IsRunning(option, out _));
}

app.MapGet("/api/games", () => Results.Ok(config.Config.Games.Select(g => ToDto(config, g)).ToList()));

app.MapGet("/api/settings", () => Results.Ok(new
{
    downloadLimitEnabled = config.Config.Download.LimitEnabled,
    downloadSpeedMbps = config.Config.Download.MaxSpeedMbps,
}));

app.MapPost("/api/settings/download", (DownloadRequest req) =>
{
    config.Config.Download.LimitEnabled = req.LimitEnabled;
    config.Config.Download.MaxSpeedMbps = Math.Clamp(req.MaxSpeedMbps, 5, 200);
    config.Save();
    return Results.Ok();
});

app.MapGet("/art/{id}/{kind}", (string id, string kind) =>
{
    var game = config.Config.Games.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
    if (game is null) return Results.NotFound();
    var path = config.ResolveAssetPath(kind == "logo" ? game.Logo : game.Art);
    if (path is null || !File.Exists(path)) return Results.NotFound();
    var mime = Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream",
    };
    return Results.File(path, mime, enableRangeProcessing: false);
});

app.MapPost("/api/games/{id}/launch", async (string id, CancellationToken ct) =>
{
    var game = config.Config.Games.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
    if (game is null) return Results.NotFound(new { error = "Unknown game." });
    var setting = config.GetSetting(game);
    string message = "";
    var result = await launch.LaunchAsync(game, setting, m => message = m, ct);
    return Results.Ok(new { result = result.ToString(), message });
});

app.MapPost("/api/games/{id}/option", (string id, OptionRequest req) =>
{
    var game = config.Config.Games.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
    if (game is null) return Results.NotFound(new { error = "Unknown game." });
    if (game.GetOption(req.OptionId) is null) return Results.BadRequest(new { error = "Unknown install option." });
    config.GetSetting(game).SelectedOption = req.OptionId;
    config.Save();
    return Results.Ok(ToDto(config, game));
});

app.MapPost("/api/games/{id}/strategy", (string id, StrategyRequest req) =>
{
    var game = config.Config.Games.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
    if (game is null) return Results.NotFound(new { error = "Unknown game." });
    if (!Enum.TryParse<LaunchStrategy>(req.Strategy, ignoreCase: true, out var strategy))
        return Results.BadRequest(new { error = "Unknown strategy (Auto, Direct, Hidden)." });
    config.GetSetting(game).Strategy = strategy;
    config.Save();
    return Results.Ok(ToDto(config, game));
});

app.MapPost("/api/rescan", () =>
{
    var (found, changed) = config.DiscoverAndMerge();
    return Results.Ok(new { found, changed, games = config.Config.Games.Select(g => ToDto(config, g)).ToList() });
});

app.Run();

public sealed record OptionDto(string Id, string Label, string Mode, int? SteamAppId);

public sealed record GameDto(
    string Id, string Name, string Tagline, string Accent, bool Detected, string? AssetSource,
    string? ArtUrl, string? LogoUrl, LauncherHome Home,
    List<OptionDto> Options, string? SelectedOption, string Strategy, bool Running);

public sealed record OptionRequest(string OptionId);
public sealed record StrategyRequest(string Strategy);
public sealed record DownloadRequest(bool LimitEnabled, double MaxSpeedMbps);
