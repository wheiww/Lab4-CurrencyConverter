using Converter.Core;
using Microsoft.Extensions.Caching.Memory;

namespace Converter.Server;

// Один экземпляр на весь сервер. Кэш общий для всех клиентов.
public sealed class RateService(IArchive archive, IMemoryCache cache, TimeProvider clock) : IRateService
{
    private sealed record Entry(RateTable? Table);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Queue<DateTimeOffset> requests = new();

    public async Task<RateTable> GetAsync(DateOnly date, CancellationToken token)
    {
        for (var day = date; day >= CalendarLimits.First; day = day.AddDays(-1))
        {
            token.ThrowIfCancellationRequested();
            var table = await FindDayAsync(day, token);
            if (table != null) return table;
        }
        throw new RateException("В архиве нет курсов на эту дату и более ранние дни.");
    }

    private async Task<RateTable?> FindDayAsync(DateOnly day, CancellationToken token)
    {
        if (cache.TryGetValue<Entry>(day, out var item)) return item!.Table;
        await gate.WaitAsync(token);
        try
        {
            // Пока ждали, другой запрос мог уже заполнить кэш.
            if (cache.TryGetValue<Entry>(day, out item)) return item!.Table;
            await WaitForQuotaAsync(token);
            var result = await archive.ReadAsync(day, token);
            var ttl = result == null ? TimeSpan.FromMinutes(15) : TimeSpan.FromHours(24);
            cache.Set(day, new Entry(result), new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(ttl).SetSize(1));
            return result;
        }
        finally { gate.Release(); }
    }

    // Ограничения поставщика в пределах одного процесса, включая неудачные попытки.
    private async Task WaitForQuotaAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        while (requests.TryPeek(out var old) && old <= now.AddDays(-1))
            requests.Dequeue();
        if (requests.Count >= 10000)
            throw new HttpRequestException("Достигнут суточный лимит источника.");
        if (requests.Count > 0)
        {
            var next = requests.Last().AddMilliseconds(1050);
            if (requests.Count >= 30)
            {
                var minute = requests.ElementAt(requests.Count - 30).AddMinutes(1);
                if (minute > next) next = minute;
            }
            if (next > now) await Task.Delay(next - now, clock, token);
        }
        requests.Enqueue(clock.GetUtcNow());
    }
}
