using Converter.Core;

namespace Converter.Mobile;

// Выбранный адрес сохраняется между запусками. HTTP разрешён только для локальной отладки.
public sealed class ServerConnection : IRateService, IDisposable
{
    private const string Key = "server-url";
    private const string Emulator = "http://10.0.2.2:5184/";
    private HttpClient client;
    public string Address => client.BaseAddress!.AbsoluteUri;

    public ServerConnection()
    {
        var address = DeviceInfo.Current.DeviceType == DeviceType.Virtual
            ? Emulator : "http://127.0.0.1:5184/";
        client = CreateClient(new Uri(Preferences.Default.Get(Key, address)));
    }

    private static HttpClient CreateClient(Uri address) =>
        new() { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };

    public bool TrySetAddress(string text)
    {
        if (!Uri.TryCreate(text.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !(uri.Scheme == "https" || (uri.Scheme == "http" &&
                uri.Host is "127.0.0.1" or "localhost" or "10.0.2.2"))) return false;
        client.Dispose();
        client = CreateClient(uri);
        Preferences.Default.Set(Key, Address);
        return true;
    }

    public Task<RateTable> GetAsync(DateOnly date, CancellationToken token) =>
        new RateClient(client).GetAsync(date, token);

    public void Dispose() => client.Dispose();
}
