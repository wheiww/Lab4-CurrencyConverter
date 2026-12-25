using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Converter.Core;

public sealed class ConverterViewModel(IRateService service) : INotifyPropertyChanged, IDisposable
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private CancellationTokenSource? active;
    private Currency[] currencies = [];
    private Currency? from, to;
    private string left = "1", right = "", error = "", inputError = "";
    private bool editingRight, busy;
    private DateOnly selected = CalendarLimits.Today;
    private DateOnly? actual;
    private string fromCode = "USD", toCode = "RUB";

    public event PropertyChangedEventHandler? PropertyChanged;
    public Currency[] Currencies => currencies;
    public DateOnly SelectedDate => selected;
    public DateOnly? ActualDate => actual;
    public bool IsBusy => busy;
    public bool HasRates => actual != null;
    public string Error => error;
    public string InputError => inputError;
    public string Hint => actual is null ? "" : actual == selected
        ? $"Курсы ЦБ РФ на {actual:dd.MM.yyyy}"
        : $"На {selected:dd.MM.yyyy} курсов нет. Найдены курсы за {actual:dd.MM.yyyy}.";
    public string Rate => from == null || to == null ? "" :
        $"1 {from.Code} = {Format(Convert(1m, from, to), 8)} {to.Code}";

    public Currency? From
    {
        get => from;
        set
        {
            if (value == null || value == from || !currencies.Contains(value)) return;
            fromCode = value.Code;
            from = value;
            Notify();
            Recalculate();
        }
    }

    public Currency? To
    {
        get => to;
        set
        {
            if (value == null || value == to || !currencies.Contains(value)) return;
            toCode = value.Code;
            to = value;
            Notify();
            Recalculate();
        }
    }

    public string Left
    {
        get => left;
        set => Edit(value ?? "", false);
    }

    public string Right
    {
        get => right;
        set => Edit(value ?? "", true);
    }

    public void Swap()
    {
        if (!HasRates) return;
        (from, to) = (to, from);
        (fromCode, toCode) = (toCode, fromCode);
        Notify(nameof(From));
        Notify(nameof(To));
        Recalculate();
    }

    public async Task LoadAsync(DateOnly date)
    {
        active?.Cancel();
        using var current = new CancellationTokenSource();
        active = current;
        selected = date;
        busy = true;
        actual = null;
        currencies = [];
        from = to = null;
        error = "";
        Recalculate();
        NotifyTable();
        try
        {
            if (date < CalendarLimits.First || date > CalendarLimits.Today)
                throw new RateException("Выберите дату с 01.01.1998 по сегодня.");
            var table = await service.GetAsync(date, current.Token);
            // Устаревший ответ не должен заменить данные более нового запроса.
            if (current != active) return;
            if (table.Date < CalendarLimits.First || table.Date > date ||
                table.Currencies is not { Length: >= 2 } ||
                table.Currencies.Any(c => c is null || c.Nominal <= 0 || c.Value <= 0 ||
                    string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Code)) ||
                !table.Currencies.Contains(Currency.Ruble) ||
                table.Currencies.DistinctBy(c => c.Code).Count() != table.Currencies.Length)
                throw new RateException("Получены некорректные курсы.");
            currencies = table.Currencies;
            to = currencies.FirstOrDefault(c => c.Code == toCode) ?? Currency.Ruble;
            from = currencies.FirstOrDefault(c => c.Code == fromCode)
                ?? currencies.First(c => c.Code != to.Code);
            (fromCode, toCode) = (from.Code, to.Code);
            actual = table.Date;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or RateException or JsonException or IOException)
        {
            if (current != active) return;
            error = ex switch
            {
                RateException => ex.Message,
                OperationCanceledException => "Время ожидания истекло. Повторите запрос.",
                JsonException => "Не удалось прочитать ответ сервера.",
                _ => "Нет связи с сервером. Проверьте адрес и подключение."
            };
        }
        finally
        {
            if (active == current)
            {
                active = null;
                busy = false;
                Recalculate();
                NotifyTable();
            }
        }
    }

    private void Edit(string text, bool isRight)
    {
        if (text == (isRight ? right : left)) return;
        editingRight = isRight;
        if (isRight) right = text;
        else left = text;
        Notify(isRight ? nameof(Right) : nameof(Left));
        Recalculate();
    }

    private static decimal Convert(decimal amount, Currency source, Currency target) =>
        amount * source.RublesPerUnit / target.RublesPerUnit;

    private static string Format(decimal amount, int digits) =>
        decimal.Round(amount, digits, MidpointRounding.AwayFromZero)
            .ToString("0." + new string('#', digits), Ru);

    private void Recalculate()
    {
        var source = editingRight ? to : from;
        var target = editingRight ? from : to;
        var text = (editingRight ? right : left).Trim().Replace(',', '.');
        string result = "";
        inputError = "";
        if (text.Length > 0 && text != ".")
        {
            if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var amount))
                inputError = "Введите неотрицательное число с одной запятой или точкой.";
            else if (source != null && target != null)
            {
                try
                {
                    result = Format(Convert(amount, source, target), 8);
                }
                catch (OverflowException) { inputError = "Слишком большая сумма."; }
            }
        }
        // Записываем результат в поле напрямую, чтобы не вызвать ответный пересчёт.
        if (editingRight) left = result;
        else right = result;
        Notify(editingRight ? nameof(Left) : nameof(Right));
        Notify(nameof(InputError));
        Notify(nameof(Rate));
    }

    private void NotifyTable()
    {
        foreach (var name in new[] { nameof(SelectedDate), nameof(ActualDate), nameof(Currencies),
            nameof(From), nameof(To), nameof(IsBusy), nameof(HasRates), nameof(Hint), nameof(Error) })
            Notify(name);
    }

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        var last = active;
        active = null;
        last?.Cancel();
    }
}
