namespace LuciaMemberApp.Services;

/// <summary>The saved key or token no longer works; the member must pair or sign in again.</summary>
public sealed class LuciaAuthException() : LuciaApiException("This device is no longer signed in. Pair it again or sign in.");
