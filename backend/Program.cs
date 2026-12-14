using TradingPets.Api.FeatureRegistration;

var builder = WebApplication.CreateBuilder(args);
var features = BackendFeatures.Discover();

builder.Services.AddHealthChecks();
foreach (var feature in features)
{
    feature.RegisterServices(builder.Services, builder.Configuration);
}

var app = builder.Build();
app.MapHealthChecks("/health/ready");
foreach (var feature in features)
{
    feature.MapEndpoints(app);
}

await using (var scope = app.Services.CreateAsyncScope())
{
    var tasks = scope.ServiceProvider.GetServices<IBackendStartupTask>();
    foreach (var task in tasks.OrderBy(task => task.Order))
    {
        await task.RunAsync(app.Lifetime.ApplicationStopping);
    }
}

await app.RunAsync();
