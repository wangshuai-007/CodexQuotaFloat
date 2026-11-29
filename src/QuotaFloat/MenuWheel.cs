using System.Windows;
using System.Windows.Controls;

namespace QuotaFloat;

/// <summary>最后一项是中心的退出按钮，其余可见操作均匀排在圆环上。</summary>
internal sealed class MenuWheel : Panel
{
    private const double Diameter = 140;
    private const double Radius = 46;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement item in InternalChildren) item.Measure(new Size(Diameter, Diameter));
        return new Size(Diameter, Diameter);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(item => item.Visibility != Visibility.Collapsed).ToArray();
        var ringCount = visible.Length - 1;
        for (var i = 0; i < visible.Length; i++)
        {
            var x = finalSize.Width / 2;
            var y = finalSize.Height / 2;
            if (i < ringCount)
            {
                var angle = Math.Tau * i / ringCount;
                x += Radius * Math.Sin(angle);
                y -= Radius * Math.Cos(angle);
            }
            var size = visible[i].DesiredSize;
            visible[i].Arrange(new Rect(new Point(x - size.Width / 2, y - size.Height / 2), size));
        }
        return finalSize;
    }
}
