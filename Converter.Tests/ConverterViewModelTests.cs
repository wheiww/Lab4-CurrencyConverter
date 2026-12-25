using Converter.Core;

namespace Converter.Tests;

public class ConverterViewModelTests
{
    private static readonly DateOnly Day = new(2024, 3, 2);
    private static readonly Currency Usd = new("USD", "Доллар США", 1, 90m);
    private static readonly Currency Eur = new("EUR", "Евро", 1, 100m);
    private static readonly Currency Jpy = new("JPY", "Японских иен", 100, 60m);
    private static RateTable Sample(DateOnly day) => new(day, [Currency.Ruble, Usd, Eur, Jpy]);

    private sealed class Stub(Func<DateOnly, Task<RateTable>> get) : IRateService
    {
        public Task<RateTable> GetAsync(DateOnly date, CancellationToken token) => get(date);
    }

    private static async Task<ConverterViewModel> Ready()
    {
        var vm = new ConverterViewModel(new Stub(d => Task.FromResult(Sample(d))));
        await vm.LoadAsync(Day);
        return vm;
    }

    [Fact]
    public async Task InitialPairIsDollarToRuble()
    {
        using var vm = await Ready();
        Assert.Equal("USD", vm.From!.Code);
        Assert.Equal("RUB", vm.To!.Code);
        Assert.Equal("90", vm.Right);
        Assert.Equal("1 USD = 90 RUB", vm.Rate);
        Assert.True(vm.HasRates);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task InputAcceptsCommaAndPoint()
    {
        using var vm = await Ready();
        vm.Left = "2,5";
        Assert.Equal("225", vm.Right);
        vm.Left = "3.25";
        Assert.Equal("292,5", vm.Right);
        Assert.Equal("3.25", vm.Left);
    }

    [Fact]
    public async Task RightInputRecalculatesLeftAndKeepsSourcePrecision()
    {
        using var vm = await Ready();
        vm.Right = "1,00";
        Assert.Equal("0,01111111", vm.Left);
        Assert.Equal("1,00", vm.Right);
        vm.From = Eur;
        Assert.Equal("0,01", vm.Left);
        Assert.Equal("1,00", vm.Right);
    }

    [Fact]
    public async Task ChangingBothCurrenciesUsesTheirNominals()
    {
        using var vm = await Ready();
        vm.Left = "200";
        vm.From = Jpy;
        Assert.Equal("120", vm.Right);
        vm.To = Eur;
        Assert.Equal("1,2", vm.Right);
        vm.Right = "3";
        Assert.Equal("500", vm.Left);
    }

    [Fact]
    public async Task ConversionBetweenForeignCurrenciesWorksInBothDirections()
    {
        using var vm = await Ready();
        vm.To = Eur;
        vm.Left = "100";
        Assert.Equal("90", vm.Right);
        vm.Right = "45";
        Assert.Equal("50", vm.Left);
    }

    [Fact]
    public async Task SwapKeepsLastEditedField()
    {
        using var vm = await Ready();
        vm.Right = "2";
        vm.Swap();
        Assert.Equal("RUB", vm.From!.Code);
        Assert.Equal("USD", vm.To!.Code);
        Assert.Equal("180", vm.Left);
        Assert.Equal("2", vm.Right);
    }

    [Fact]
    public async Task SameCurrencyAndZeroAreValid()
    {
        using var vm = await Ready();
        vm.To = Usd;
        vm.Left = "0";
        Assert.Equal("0", vm.Right);
        vm.Left = "17,25";
        Assert.Equal("17,25", vm.Right);
        Assert.Equal("", vm.InputError);
    }

    [Fact]
    public async Task InvalidInputClearsOldResultAndCanBeCorrected()
    {
        using var vm = await Ready();
        foreach (var invalid in new[] { "abc", "-1", "2,7.8", "79228162514264337593543950335" })
        {
            vm.Left = invalid;
            Assert.Equal("", vm.Right);
            Assert.NotEmpty(vm.InputError);
        }
        vm.Left = "1,";
        Assert.Equal("90", vm.Right);
        vm.Left = "";
        Assert.Equal("", vm.Right);
        Assert.Equal("", vm.InputError);
    }

    [Fact]
    public async Task HintContainsBothDatesOnWeekend()
    {
        using var vm = new ConverterViewModel(new Stub(_ => Task.FromResult(Sample(Day))));
        await vm.LoadAsync(Day.AddDays(1));
        Assert.Equal(Day, vm.ActualDate);
        Assert.Contains("03.03.2024", vm.Hint);
        Assert.Contains("02.03.2024", vm.Hint);
    }

    [Fact]
    public async Task NewDateKeepsPairAndRecalculatesLastInput()
    {
        using var vm = new ConverterViewModel(new Stub(d => Task.FromResult(d == Day
            ? Sample(d) : new RateTable(d, [Currency.Ruble, Eur with { Value = 50m }]))));
        await vm.LoadAsync(Day);
        vm.From = Eur;
        vm.Right = "300";
        await vm.LoadAsync(Day.AddDays(1));
        Assert.Equal("EUR", vm.From!.Code);
        Assert.Equal("6", vm.Left);
        Assert.Equal("300", vm.Right);
    }

    [Fact]
    public async Task LateResponseCannotOverwriteNewSelection()
    {
        var first = new TaskCompletionSource<RateTable>();
        using var vm = new ConverterViewModel(new Stub(d => d == Day
            ? first.Task : Task.FromResult(Sample(d))));
        var pending = vm.LoadAsync(Day);
        Assert.True(vm.IsBusy);
        await vm.LoadAsync(Day.AddDays(1));
        first.SetResult(Sample(Day));
        await pending;
        Assert.Equal(Day.AddDays(1), vm.ActualDate);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FailureRemovesStaleRatesAndRetryRestoresThem()
    {
        using var vm = new ConverterViewModel(new Stub(d => d == Day
            ? Task.FromResult(Sample(d)) : throw new HttpRequestException()));
        await vm.LoadAsync(Day);
        await vm.LoadAsync(Day.AddDays(1));
        Assert.NotEmpty(vm.Error);
        Assert.False(vm.HasRates);
        Assert.Equal("", vm.Right);
        await vm.LoadAsync(Day);
        Assert.Equal("", vm.Error);
        Assert.Equal("90", vm.Right);
    }

    [Fact]
    public async Task CurrencyChangeNotifiesBothResultAndRate()
    {
        using var vm = await Ready();
        var changes = new List<string>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName!);
        vm.To = Jpy;
        Assert.Contains(nameof(vm.Right), changes);
        Assert.Contains(nameof(vm.Rate), changes);
        Assert.Equal("150", vm.Right);
    }

    [Fact]
    public async Task RejectsMissingDateAndBrokenNominal()
    {
        foreach (var table in new[] {
            Sample(default),
            new RateTable(Day, [Currency.Ruble, Usd with { Nominal = 0 }]),
            new RateTable(Day, [Currency.Ruble, Currency.Ruble])
        })
        {
            using var vm = new ConverterViewModel(new Stub(_ => Task.FromResult(table)));
            await vm.LoadAsync(Day);
            Assert.False(vm.HasRates);
            Assert.NotEmpty(vm.Error);
            Assert.Equal("", vm.Right);
        }
    }
}
