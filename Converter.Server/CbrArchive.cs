using System.Net;
using System.Text.Json;
using Converter.Core;

namespace Converter.Server;

public interface IArchive
{
    Task<RateTable?> ReadAsync(DateOnly date, CancellationToken token);
}

public sealed class CbrArchive(HttpClient http) : IArchive
{
    // DateTimeOffset сохраняет московский день, даже если сервер запущен в UTC.
    private sealed record Document(DateTimeOffset Date, Dictionary<string, Quote>? Valute);
    private sealed record Quote(string CharCode, string Name, int Nominal, decimal Value);

    public async Task<RateTable?> ReadAsync(DateOnly date, CancellationToken token)
    {
        var path = FormattableString.Invariant($"archive/{date:yyyy'/'MM'/'dd}/daily_json.js");
        using var response = await http.GetAsync(path, token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(token);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Ожидался объект JSON.");
        if (document.RootElement.TryGetProperty("code", out var code) &&
            code.ToString() == "404") return null;
        var data = document.Deserialize<Document>() ?? throw new JsonException();
        if (data.Valute == null || data.Date == default) throw new JsonException();
        if (data.Valute.Count == 0) return null;
        var day = DateOnly.FromDateTime(data.Date.DateTime);
        if (day > date) throw new JsonException("Дата курса позже запрошенной.");

        var list = new List<Currency> { Currency.Ruble };
        foreach (var (key, quote) in data.Valute.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (key == "RUB") continue;
            if (quote == null || quote.CharCode != key || key.Length != 3 ||
                string.IsNullOrWhiteSpace(quote.Name) || quote.Nominal < 1 || quote.Value <= 0)
                throw new JsonException("Некорректная запись курса.");
            list.Add(new Currency(quote.CharCode, quote.Name, quote.Nominal, quote.Value));
        }
        if (list.Count == 1) return null;
        return new RateTable(day, list.ToArray());
    }
}
