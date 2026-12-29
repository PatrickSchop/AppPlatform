using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SignalSpike;

var builder = FunctionsApplication.CreateBuilder(args);
builder.Services.AddSingleton<Waits>();
builder.ConfigureFunctionsWebApplication();
await builder.Build().RunAsync();
