using Avalonia.Controls;

namespace LuciaMemberApp.Views;

public partial class SignInView : UserControl
{
    public SignInView() => InitializeComponent();

    internal void RevealFields()
    {
        if (Fields.Bounds.Height <= Bounds.Height)
        {
            Fields.BringIntoView();
        }
        else if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox focused)
        {
            focused.BringIntoView();
        }
    }
}
