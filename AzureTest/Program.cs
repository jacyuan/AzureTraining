using AzureTest.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<IGameService, GameService>();
builder.Services.AddSingleton<IServiceBusTopicService, ServiceBusTopicService>();
builder.Services.AddHttpClient<IGameReportService, GameReportService>();
builder.Services.AddSingleton<SseClientManager>();
builder.Services.AddHostedService<GameEventProcessor>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthorization();

app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
