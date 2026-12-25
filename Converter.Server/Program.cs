using System.Globalization;
using System.Text.Json;
using Converter.Core;
using Converter.Server;
using Converter.Server.Components;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IArchive>(_ => new CbrArchive(new HttpClient(
    new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
{
    BaseAddress = new Uri("https://www.cbr-xml-daily.ru/"),
    Timeout = TimeSpan.FromSeconds(12)
}));
// Не ограничиваем общий кэш ASP.NET, у курсов отдельный кэш на 512 дат.
builder.Services.AddSingleton<IRateService>(services => new RateService(
    services.GetRequiredService<IArchive>(),
    new MemoryCache(new MemoryCacheOptions { SizeLimit = 512 }),
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddTransient<ConverterViewModel>();

var app = builder.Build();
app.MapStaticAssets();
app.UseAntiforgery();

app.MapGet("/api/rates/{date}", async Task<IResult> (string date,
    IRateService service, CancellationToken token) =>
{
    if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var day) || day > CalendarLimits.Today || day < CalendarLimits.First)
        return Results.BadRequest("Выберите дату с 1998-01-01 по сегодня в формате yyyy-MM-dd.");
    try
    {
        return Results.Ok(await service.GetAsync(day, token));
    }
    catch (RateException ex) { return Results.NotFound(ex.Message); }
    catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
        or OperationCanceledException && !token.IsCancellationRequested)
    {
        app.Logger.LogWarning(ex, "Ошибка архива за {Day}", day);
        return Results.Problem("Нет ответа от архива курсов.", statusCode: 502);
    }
});
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
