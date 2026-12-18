using Larek;

if (args.Contains("--self-test"))
{
    Verification.Run();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Services.AddRazorPages();
if (builder.Configuration.GetValue<bool>("Game:SeparatePlayers"))
{
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<GameStore>(services =>
    {
        var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext!;
        var environment = services.GetRequiredService<IWebHostEnvironment>();
        var configuration = services.GetRequiredService<IConfiguration>();
        string directory = configuration["Game:PlayersPath"] ??
            Path.Combine(environment.ContentRootPath, "save", "players");
        return new GameStore(PlayerSavePath.Resolve(context, directory));
    });
}
else
{
    builder.Services.AddSingleton<GameStore>();
}
var app = builder.Build();
app.UseStaticFiles();
app.MapRazorPages();
app.Run();