using Converter.Core;

namespace Converter.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddSingleton<ServerConnection>();
        builder.Services.AddSingleton<IRateService>(s => s.GetRequiredService<ServerConnection>());
        builder.Services.AddSingleton<ConverterViewModel>();
        builder.Services.AddSingleton<MainPage>();
        return builder.Build();
    }
}

public sealed class App : Application
{
    private readonly MainPage page;
    public App(MainPage page)
    {
        UserAppTheme = AppTheme.Light;
        this.page = page;
    }
    protected override Window CreateWindow(IActivationState? activationState) => new(page);
}
