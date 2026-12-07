using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LocalWriter;

public partial class MainWindow
{
    private sealed record PageRoute(string Title, FrameworkElement View, Action? Returned, IInputElement? PreviousFocus);
    private readonly Stack<PageRoute> _routes = new();
    internal FrameworkElement? ActivePage => _routes.TryPeek(out var route) ? route.View : null;

    internal void PushPage(string title, FrameworkElement view, Action? returned = null)
    {
        _routes.Push(new(title, view, returned, Keyboard.FocusedElement));
        ShowRoute();
    }

    internal void PopPage()
    {
        if (!_routes.TryPop(out var route))
            return;
        ShowRoute();
        if (route.PreviousFocus is UIElement { IsEnabled: true, IsVisible: true } prior)
            prior.Focus();
        route.Returned?.Invoke();
    }

    private void ReturnPage(object sender, RoutedEventArgs e) => PopPage();

    private void ClearRoutes()
    {
        while (_routes.TryPop(out var route))
            route.Returned?.Invoke();
        ShowRoute();
    }

    private void ShowRoute()
    {
        RouteHost.Content = null;
        if (_routes.TryPeek(out var route))
        {
            RouteTitle.Text = route.Title;
            RouteHost.Content = route.View;
        }
        RouteCanvas.Visibility = _routes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdatePageAccess();
    }

    private void UpdatePageAccess()
    {
        bool routeOpen = _routes.Count != 0;
        PageCanvas.IsEnabled = HomePanel.IsEnabled = !routeOpen && SearchCanvas.Visibility != Visibility.Visible;
        SearchField.IsEnabled = TagsButton.IsEnabled = !routeOpen;
    }
}
