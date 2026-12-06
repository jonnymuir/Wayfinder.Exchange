using Wayfinder.Exchange.ReferenceApp;

// A local reference host: Wayfinder with Exchange as a support system, everything in memory.
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddReferenceApp(Path.Combine(AppContext.BaseDirectory, "blueprints"));

var app = builder.Build();
app.UseReferenceApp();
app.MapReferenceApp();
app.Run();
