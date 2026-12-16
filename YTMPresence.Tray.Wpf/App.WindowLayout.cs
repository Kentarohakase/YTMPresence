using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace YTMPresence.TrayWpf;

internal static class DpiSetup
{
  // Even the App static constructor runs too late. WPF has already selected system DPI there.
  [System.Runtime.CompilerServices.ModuleInitializer]
  internal static void Initialize()
  {
    System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
  }
}

public partial class App
{
  private void FitDialogOnLoad(object sender, RoutedEventArgs e)
  {
    var window = (Window)sender;
    FitDialog(window);
    window.LocationChanged += OnMonitorChanged;
    window.DpiChanged += OnMonitorChanged;
    window.Unloaded += Detach;
  }

  private static void Detach(object sender, RoutedEventArgs e)
  {
    var window = (Window)sender;
    window.LocationChanged -= OnMonitorChanged;
    window.DpiChanged -= OnMonitorChanged;
    window.Unloaded -= Detach;
  }

  private static void OnMonitorChanged(object? sender, EventArgs e)
    => FitDialog((Window)sender!);

  private static void FitDialog(Window window)
  {
    var handle = new WindowInteropHelper(window).Handle;
    var area = Screen.FromHandle(handle).WorkingArea;
    var dpi = VisualTreeHelper.GetDpi(window);
    // Screen reports physical pixels. WPF window dimensions include the frame, in DIPs.
    window.MaxWidth = Math.Floor(area.Width / dpi.DpiScaleX);
    window.MaxHeight = Math.Floor(area.Height / dpi.DpiScaleY);
    if (window.WindowState == WindowState.Normal)
    {
      if (window.ActualWidth > window.MaxWidth)
        window.Left = area.Left / dpi.DpiScaleX;
      if (window.ActualHeight > window.MaxHeight)
        window.Top = area.Top / dpi.DpiScaleY;
    }
  }
}
