using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReceiptFlow.LocalAccess;
using ReceiptFlow.Receipts;

var key = LocalEnvironment.RequireProcessorKey(Environment.GetEnvironmentVariable);
var builder = FunctionsApplication.CreateBuilder(args);
builder.Services.AddSingleton(new LocalSessions(key, TimeProvider.System));
builder.Services.AddSingleton<StorageProbe>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReceiptStore>();
builder.Build().Run();
