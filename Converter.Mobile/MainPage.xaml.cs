using Converter.Core;

namespace Converter.Mobile;

public partial class MainPage : ContentPage
{
    private readonly ConverterViewModel model;
    private readonly ServerConnection server;

    public MainPage(ConverterViewModel model, ServerConnection server)
    {
        InitializeComponent();
        this.model = model;
        this.server = server;
        BindingContext = model;
        Calendar.MinimumDate = CalendarLimits.First.ToDateTime(TimeOnly.MinValue);
        Calendar.MaximumDate = CalendarLimits.Today.ToDateTime(TimeOnly.MinValue);
        Calendar.Date = model.SelectedDate.ToDateTime(TimeOnly.MinValue);
        Calendar.DateSelected += async (_, _) =>
        {
            if (Calendar.Date is DateTime value)
                await model.LoadAsync(DateOnly.FromDateTime(value));
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!model.HasRates && !model.IsBusy) await model.LoadAsync(model.SelectedDate);
    }

    private void Swap(object? sender, EventArgs e) => model.Swap();

    private async void Reload(object? sender, EventArgs e) =>
        await model.LoadAsync(model.SelectedDate);

    private async void ConfigureServer(object? sender, EventArgs e)
    {
        string? address = await DisplayPromptAsync("Адрес сервера",
            "Для эмулятора — http://10.0.2.2:5184, для USB с adb reverse — http://127.0.0.1:5184.",
            "Сохранить", "Отмена", initialValue: server.Address, keyboard: Keyboard.Url);
        if (address == null) return;
        if (!server.TrySetAddress(address))
        {
            await DisplayAlertAsync("Некорректный адрес", "Введите HTTPS-адрес или адрес локального сервера.", "ОК");
            return;
        }
        await model.LoadAsync(model.SelectedDate);
    }
}
