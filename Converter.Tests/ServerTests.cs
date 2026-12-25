using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Converter.Core;
using Converter.Server;
using Microsoft.Extensions.Caching.Memory;

namespace Converter.Tests;

public class ServerTests
{
    private static readonly DateOnly Day = new(2024, 3, 2);
    private static readonly RateTable Sample = new(Day,
        [Currency.Ruble, new Currency("JPY", "Японских иен", 100, 60m)]);

    private sealed class Archive(Func<DateOnly, RateTable?> read) : IArchive
    {
        public List<DateOnly> Calls { get; } = [];
        public async Task<RateTable?> ReadAsync(DateOnly date, CancellationToken token)
        {
            Calls.Add(date);
            await Task.Yield();
            return read(date);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,
            CancellationToken token) => Task.FromResult(respond(message));
    }

    private static HttpClient Http(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Handler(respond)) { BaseAddress = new Uri("https://example.test/") };

    [Fact]
    public async Task ArchiveReadsNamesAndNominalsAndPreservesMoscowDate()
    {
        using var http = Http(request =>
        {
            Assert.Equal("/archive/2024/03/02/daily_json.js", request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {"Date":"2024-03-02T00:00:00+03:00","Valute":{
                 "JPY":{"CharCode":"JPY","Name":"Японских иен","Nominal":100,"Value":60.0000}}}
                """, Encoding.UTF8, "application/json")
            };
        });
        var result = await new CbrArchive(http).ReadAsync(Day, default);
        Assert.Equal(Day, result!.Date);
        Assert.Equal(Sample.Currencies, result.Currencies);
    }

    [Fact]
    public async Task LooksBackOneDayAtATimeAndCachesMissingDays()
    {
        var archive = new Archive(d => d == Day ? Sample : null);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RateService(archive, cache, TimeProvider.System);
        var selected = Day.AddDays(2);
        Assert.Equal(Day, (await service.GetAsync(selected, default)).Date);
        Assert.Equal(Day, (await service.GetAsync(selected, default)).Date);
        Assert.Equal(new[] { selected, Day.AddDays(1), Day }, archive.Calls.ToArray());
    }

    [Fact]
    public async Task ConcurrentRequestsShareOneDownload()
    {
        var archive = new Archive(_ => Sample);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RateService(archive, cache, TimeProvider.System);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => service.GetAsync(Day, default)));
        Assert.Single(archive.Calls);
    }

    [Fact]
    public async Task NetworkFailureIsNotCachedOrTreatedAsWeekend()
    {
        int count = 0;
        var archive = new Archive(_ => ++count == 1 ? throw new HttpRequestException() : Sample);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RateService(archive, cache, TimeProvider.System);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetAsync(Day, default));
        Assert.Equal(Day, (await service.GetAsync(Day, default)).Date);
        Assert.Equal(new[] { Day, Day }, archive.Calls.ToArray());
    }

    [Fact]
    public async Task HandlesBothKindsOfMissingResponse()
    {
        using var missing = Http(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var body = Http(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("""{"error":"Not found","code":404}""") });
        Assert.Null(await new CbrArchive(missing).ReadAsync(Day, default));
        Assert.Null(await new CbrArchive(body).ReadAsync(Day, default));
    }

    [Fact]
    public async Task ServerErrorAndInvalidJsonDoNotCauseFallback()
    {
        using var error = Http(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var bad = Http(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("<html>error</html>") });
        await Assert.ThrowsAsync<HttpRequestException>(() => new CbrArchive(error).ReadAsync(Day, default));
        await Assert.ThrowsAnyAsync<JsonException>(() => new CbrArchive(bad).ReadAsync(Day, default));
    }

    [Fact]
    public async Task PhoneUsesProxyPathAndDeserializesActualDate()
    {
        using var http = Http(request =>
        {
            Assert.Equal("https://example.test/api/rates/2024-03-03", request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Sample) };
        });
        var response = await new RateClient(http).GetAsync(Day.AddDays(1), default);
        Assert.Equal(Day, response.Date);
        Assert.Equal(Sample.Currencies, response.Currencies);
    }

    [Fact]
    public async Task StopsAtStartOfCalendar()
    {
        var archive = new Archive(_ => null);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RateService(archive, cache, TimeProvider.System);
        await Assert.ThrowsAsync<RateException>(() => service.GetAsync(CalendarLimits.First, default));
        Assert.Single(archive.Calls);
    }
}
