using FqOfficeReservation.Infrastructure;
using FqOfficeReservation.Web;

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(builder.Configuration["Kestrel:Endpoints:Http:Url"]))
    builder.WebHost.UseUrls("http://0.0.0.0:8080"); // App Service Builder expects port 8080

builder.AddOfficeApp();      // services, cookie auth, policies (no external packages)
builder.AddInfrastructure(); // Azure SQL / in-memory store, Entra ID, e-mail

var app = builder.Build();
await app.InitializeInfrastructureAsync();
app.UseOfficeApp();
app.Run();

public partial class Program;
