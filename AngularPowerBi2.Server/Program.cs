using AngularPowerBi2.Server.Models;
using AngularPowerBi2.Server.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;


var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

// Configuration
builder.Services.Configure<AzureAdOptions>(builder.Configuration.GetSection("AzureAd"));
builder.Services.Configure<PowerBiOptions>(builder.Configuration.GetSection("PowerBi"));

// CORS: permitir tu frontend (dev). Ajusta orígenes según tu entorno.
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(
                "http://localhost:4200",   // Angular CLI (http)
                "https://localhost:4200",  // Angular (https) if used
                "https://localhost:56621",  // Spa proxy server url (si aplica)
                "http://localhost:65067" //React
            )
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});


// Services
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IPowerBiService, PowerBiService>();
builder.Services.AddControllers();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseDefaultFiles();
app.MapStaticAssets();

// Enable CORS middleware (antes de MapControllers)
app.UseCors("AllowFrontend");

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
app.UseCors();
app.MapControllers();

app.Run();

