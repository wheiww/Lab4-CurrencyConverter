using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Converter.Core;

public sealed record Currency(string Code, string Name, int Nominal, decimal Value)
{
    [JsonIgnore] public decimal RublesPerUnit => Value / Nominal;
    [JsonIgnore] public string Title => $"{Code} · {Name}";
    public static readonly Currency Ruble = new("RUB", "Российский рубль", 1, 1m);
}

public sealed record RateTable(DateOnly Date, Currency[] Currencies);

public interface IRateService
{
    Task<RateTable> GetAsync(DateOnly date, CancellationToken token);
}

public static class CalendarLimits
{
    public static readonly DateOnly First = new(1998, 1, 1);
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
}

public sealed class RateException(string message) : Exception(message);

[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RateTable))]
internal partial class RateJsonContext : JsonSerializerContext;

// Мобильный клиент обращается только к нашему API.
public sealed class RateClient(HttpClient http) : IRateService
{
    public async Task<RateTable> GetAsync(DateOnly date, CancellationToken token)
    {
        var path = FormattableString.Invariant($"api/rates/{date:yyyy-MM-dd}");
        using var response = await http.GetAsync(path, token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new RateException("В архиве нет курсов на эту дату и более ранние дни.");
        if (response.StatusCode == HttpStatusCode.BadGateway)
            throw new RateException("Сервер не смог получить данные ЦБ. Попробуйте ещё раз.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(RateJsonContext.Default.RateTable, token)
            ?? throw new RateException("Сервер вернул пустой ответ.");
    }
}
