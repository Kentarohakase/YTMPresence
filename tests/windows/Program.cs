using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using YTMPresence.Core;
using YTMPresence.Core.Updates;
using YTMPresence.TrayWpf;

namespace YTMPresence.Windows.Tests;

internal static class Program
{
  [STAThread]
  private static void Main()
  {
    // No dispatcher loop. The app never starts the server or loads user settings.
    var app = new App();
    using var noDispatcher = app.Dispatcher.DisableProcessing();
    app.InitializeComponent();
    if (System.Windows.Forms.Application.HighDpiMode != System.Windows.Forms.HighDpiMode.PerMonitorV2)
      throw new InvalidOperationException($"Unexpected DPI mode: {System.Windows.Forms.Application.HighDpiMode}.");
    foreach (var language in new[] { "de-DE", "en-US" })
    {
      CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
      var settings = new AppSettings { SecurityToken = Guid.NewGuid().ToString("N") };
      var update = new UpdateCheckResult(true, "1.6.5", "1.7.0", "https://example.invalid/");
      var candidate = new UpdateDownloadWindow(update with
      {
        SetupDownloadUrl = "https://github.com/example/YTMPresence-1.7.0-win-x64-setup.exe",
        ChecksumsDownloadUrl = "https://github.com/example/SHA256SUMS.txt"
      }, settings);
      if (candidate.InstallButton.IsEnabled ||
          candidate.DownloadOnlyButton.IsEnabled != UpdateDownloadService.IsSigningConfigured)
        throw new InvalidOperationException("The update dialog must require a signing key and verification.");
      candidate.Close();

      Window[] windows =
      [
        new OnboardingWindow(settings, "fixture.json", "1.7.0"),
        new SettingsWindow(settings, "fixture.json"),
        new DiagnosticsWindow(() => null, settings, "fixture.json"),
        new UpdateDownloadWindow(update, settings)
      ];

      foreach (var scale in new[] { 1d, 1.25, 1.5, 1.75, 2 })
      {
        TrayChecks.Run(app, scale);
        foreach (var window in windows)
          CheckLayout(window, settings, scale);

        Console.WriteLine($"{language} at {scale:P0} passed.");
      }

      foreach (var window in windows)
        window.Close();
    }
  }

  private static void CheckLayout(Window window, AppSettings settings, double scale)
  {
    var root = (Grid)window.Content;
    VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
    if (window is SettingsWindow form)
    {
      CheckMask(form);
      form.GenerateTokenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      CheckMask(form);
      if (form.CopyTokenButton.IsEnabled)
        throw new InvalidOperationException("An unsaved token must not be copied.");
      settings.SecurityToken = Guid.NewGuid().ToString("N");
      form.TokenRotated();
      if (!form.CopyTokenButton.IsEnabled)
        throw new InvalidOperationException("The saved token should be available for copying.");
      CheckMask(form);
    }
    if (window is OnboardingWindow onboarding)
    {
      onboarding.RefreshConnection();
      CheckMask(onboarding);
    }

    TrayChecks.CheckTokenCopy(window, settings);
    var longValue = new string('W', 320);
    if (window is DiagnosticsWindow diagnostics)
      diagnostics.TrackText.Text = longValue;
    if (window is UpdateDownloadWindow downloader)
    {
      if (downloader.InstallButton.IsEnabled || downloader.DownloadOnlyButton.IsEnabled)
        throw new InvalidOperationException("An update without assets must only offer its release page.");
      downloader.TargetPathText.Text = longValue;
    }

    var status = (TextBlock)window.FindName("StatusText");
    status.Text = UiText.UpdateStatusFailed(longValue);

    // Simulate a 1024 x 720 work area and the smallest allowed window, including a frame.
    foreach (var size in new[] {
      new Size(Math.Min(window.Width, 1024 / scale) - 16, Math.Min(window.Height, 720 / scale) - 40),
      new Size(window.MinWidth - 16, window.MinHeight - 40)
    })
    {
      root.Measure(size);
      root.Arrange(new Rect(size));
      foreach (var expander in Descendants(root).OfType<Expander>().ToArray())
        expander.IsExpanded = true;
      root.Measure(size);
      root.Arrange(new Rect(size));
      root.UpdateLayout();
      var body = (ScrollViewer)root.Children[0];
      var messages = (ScrollViewer)root.Children[1];
      if ((body.ScrollableHeight > 0 && !body.IsTabStop) || !messages.IsTabStop ||
          body.ViewportHeight < 36 || messages.ViewportHeight <= 0 ||
          messages.ScrollableHeight <= 0 || status.TextWrapping != TextWrapping.Wrap)
        throw new InvalidOperationException($"{window.Title}: body or error text is inaccessible at {size}.");

      foreach (var element in Descendants(root))
      {
        if (element is TextBlock label && (LayoutInformation.GetLayoutClip(label) != null ||
            label.TranslatePoint(default, root).X + label.ActualWidth > size.Width + 1))
          throw new InvalidOperationException($"{window.Title}: clipped text at {size}.");

        if (element is not (Button or CheckBox or TextBox or ComboBox))
          continue;
        var control = (Control)element;
        var pos = control.TranslatePoint(default, root);
        if (!control.Focusable || !control.IsTabStop || control.ActualWidth < 1 ||
            pos.X < -1 || pos.X + control.ActualWidth > size.Width + 1 ||
            LayoutInformation.GetLayoutClip(control) != null ||
            (!body.IsAncestorOf(control) && (pos.Y < 0 || pos.Y + control.ActualHeight > size.Height + 1)))
          throw new InvalidOperationException($"{window.Title}: inaccessible {control.GetType().Name} {control.Name} at {size}.");
      }
    }
  }

  private static void CheckMask(Window window)
  {
    if (window.FindName("SecurityTokenBox") is not TextBlock { Text: "••••••••", ToolTip: null })
      throw new InvalidOperationException("The security token must stay masked.");
  }

  private static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
  {
    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
    {
      var child = VisualTreeHelper.GetChild(parent, i);
      if (child is FrameworkElement element)
        yield return element;
      foreach (var nested in Descendants(child))
        yield return nested;
    }
  }
}
