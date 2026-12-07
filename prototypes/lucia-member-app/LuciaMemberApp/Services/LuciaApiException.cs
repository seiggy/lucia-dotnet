namespace LuciaMemberApp.Services;

/// <summary>A request Lucia refused, with a message fit to show the member.</summary>
public class LuciaApiException(string message) : Exception(message);
