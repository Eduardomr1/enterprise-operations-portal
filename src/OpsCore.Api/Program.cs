using System.Text;
using System.Text.Json.Serialization;
using OpsCore.Api.Filters;
using OpsCore.Api.Middleware;
using OpsCore.Api.Observability;
using OpsCore.Application;
using OpsCore.Infrastructure;
using OpsCore.Infrastructure.Persistence;
using OpsCore.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers(options =>
    {
        options.Filters.Add<FluentValidationActionFilter>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(15)
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("CanApproveOrders", policy => policy.RequireRole("Admin", "OperationsManager"))
    .AddPolicy("CanManageFinance", policy => policy.RequireRole("Admin", "FinancialAnalyst"))
    .AddPolicy("CanManageWebhooks", policy => policy.RequireRole("Admin", "OperationsManager"));

builder.Services.AddCors(options =>
{
    options.AddPolicy("PortalCors", policy =>
    {
        var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? ["http://localhost:5200", "https://localhost:5201", "http://localhost:8080"];
        policy.WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("Content-Disposition", "X-Correlation-Id");
    });
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<OpsCoreDbContext>("database");

builder.Services.AddSingleton<OpsCoreMetrics>();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("OpsCore.Api", serviceVersion: "1.0.0"))
    .WithMetrics(metrics =>
    {
        metrics
            .AddMeter(OpsCoreMetrics.MeterName)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddPrometheusExporter();
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "OpsCore Enterprise Operations Portal API",
        Version = "v1",
        Description = "Clean Architecture ASP.NET Core 9 Web API for operational orders, ACID budget management, Dapper executive KPIs, and Monday.com/Wrike webhook automation."
    });

    var securityScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter JWT Bearer token: Bearer {token}",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = JwtBearerDefaults.AuthenticationScheme }
    };

    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, securityScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement { [securityScheme] = [] });
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ObservabilityMetricsMiddleware>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled", true))
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "OpsCore ERP API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseCors("PortalCors");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");
app.MapPrometheusScrapingEndpoint("/metrics").AllowAnonymous();
app.MapGet("/", () => Results.Ok(new
{
    service = "OpsCore Enterprise Operations Portal API",
    version = "1.0.0",
    docs = "/swagger",
    health = "/health",
    metrics = "/metrics"
}));

if (app.Configuration.GetValue("Database:SeedOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
    var simulatorBaseUrl = app.Configuration["Webhooks:SimulatorBaseUrl"];
    await seeder.SeedAsync(simulatorBaseUrl);
}

app.Run();

public partial class Program;
