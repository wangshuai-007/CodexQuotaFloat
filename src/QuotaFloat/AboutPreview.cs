using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>离线渲染关于页面，不发起更新检查或安装。</summary>
internal static class AboutPreview
{
    internal static void Run(string output, List<string> report)
    {
        var window = new AboutWindow();
        var panel = (FrameworkElement)window.Content;
        var texts = ((StackPanel)panel).Children.OfType<TextBlock>().ToArray();
        if (texts.Count(text => text.Visibility == Visibility.Visible) != 3)
            throw new InvalidOperationException("关于页面空闲时应只显示名称、版本和项目链接。");
        panel.Measure(new Size(500, 600));
        panel.Arrange(new Rect(0, 0, 500, panel.DesiredSize.Height));
        panel.UpdateLayout();
        var bitmap = new RenderTargetBitmap(500, (int)Math.Ceiling(panel.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen())
            dc.DrawRectangle((Brush)Application.Current.FindResource("Surface"), null, new Rect(0, 0, bitmap.Width, bitmap.Height));
        bitmap.Render(background); bitmap.Render(panel);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, "preview-about.png")); encoder.Save(file);
        window.Close();
        var candidate = new UpdateRelease(new Version(99, 0, 0), "v99.0.0",
            new Uri("https://example.invalid/setup.exe"), "setup.exe", "");
        var available = new AboutWindow(candidate);
        var availablePanel = (StackPanel)available.Content;
        if (!availablePanel.Children.OfType<TextBlock>().Any(text =>
            text.Visibility == Visibility.Visible && text.Text.Contains(candidate.Tag, StringComparison.Ordinal)))
            throw new InvalidOperationException("关于页面应显示检测到的新版本。");
        available.Close();
        report.Add("通过：关于页空闲时隐藏静态说明，仍显示发现新版的状态");
    }
}
