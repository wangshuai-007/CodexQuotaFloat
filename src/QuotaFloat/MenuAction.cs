using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaFloat;

internal static class MenuAction
{
    internal static MenuItem Create(string label, string geometry, bool checkable = false)
        => Create(label, Geometry.Parse(geometry), checkable);

    internal static MenuItem Create(string label, Geometry geometry, bool checkable = false, bool filled = false)
    {
        var item = new MenuItem
        {
            IsCheckable = checkable,
            Style = (Style)Application.Current.FindResource("IconMenuAction")
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = geometry, Stretch = Stretch.Uniform, Width = 17, Height = 17,
            StrokeThickness = 1.55, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        icon.SetBinding(filled ? Shape.FillProperty : Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(MenuItem.Foreground)) { Source = item });
        item.Header = icon;
        SetLabel(item, label);
        return item;
    }

    internal static void SetLabel(MenuItem item, string label)
    {
        AutomationProperties.SetName(item, label);
        if (item.ToolTip is TextBlock tip) tip.Text = label;
        else item.ToolTip = new TextBlock { Text = label, FontSize = 12 };
    }
}
