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
builder.Services.AddSingleton<GameStore>();
var app = builder.Build();
app.UseStaticFiles();
app.MapRazorPages();
app.Run();