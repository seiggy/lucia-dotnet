using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

public static class ErrorText
{
    public static string Describe(Exception ex, string server) => ex switch
    {
        LuciaApiException api => api.Message,
        HttpRequestException => $"Can't reach Lucia at {server}. Check the address and that this device is on your home network.",
        TaskCanceledException => "Lucia took too long to answer. Try again.",
        _ => ex.Message,
    };
}
