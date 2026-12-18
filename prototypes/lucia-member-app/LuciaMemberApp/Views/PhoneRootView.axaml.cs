using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace LuciaMemberApp.Views;

public partial class PhoneRootView : UserControl
{
    private double _safeBottom;

    public PhoneRootView()
    {
        InitializeComponent();
    }

    /// <summary>The Windows phone preview has no real insets, so it passes the iPhone 16 Pro's.</summary>
    public Thickness? SimulatedSafeArea { get; init; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var top = TopLevel.GetTopLevel(this);
        if (SimulatedSafeArea is { } simulated)
        {
            ApplySafeArea(simulated);
        }
        else if (top?.InsetsManager is { } insets)
        {
            insets.DisplayEdgeToEdgePreference = true;
            ApplySafeArea(insets.SafeAreaPadding);
            insets.SafeAreaChanged += (_, args) => ApplySafeArea(args.SafeAreaPadding);
        }
        if (top?.InputPane is { } keyboard)
        {
            keyboard.StateChanged += (_, args) =>
                SetComposerInset(args.NewState == InputPaneState.Open ? args.EndRect.Height : 0);
        }
    }

    private void OnSignInSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is SignInView signIn && e.NewSize.Height < e.PreviousSize.Height)
        {
            signIn.RevealFields();
        }
    }

    private void ApplySafeArea(Thickness safe)
    {
        Resources["SafeTop"] = new Thickness(0, safe.Top, 0, 0);
        Resources["SafeBottom"] = new Thickness(0, 0, 0, safe.Bottom);
        _safeBottom = safe.Bottom;
        SetComposerInset(0);
    }

    // With the keyboard up, the composer sits on it; otherwise it clears the home indicator.
    private void SetComposerInset(double keyboard) =>
        Resources["ComposerInset"] = new Thickness(0, 0, 0, Math.Max(keyboard, _safeBottom));
}
