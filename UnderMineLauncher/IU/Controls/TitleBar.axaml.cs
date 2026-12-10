using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace UnderMine.IU.Controls;

public partial class TitleBar : UserControl
{
    public TitleBar()
    {
        InitializeComponent();
    }

    private Window? GetWindow() => TopLevel.GetTopLevel(this) as Window;

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        GetWindow()?.BeginMoveDrag(e);
    }

    private void Minimize_OnClick(object? sender, RoutedEventArgs e)
    {
        if (GetWindow() is { } window)
            window.WindowState = WindowState.Minimized;
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => GetWindow()?.Close();
}
