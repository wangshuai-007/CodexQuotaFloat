using System.Windows.Media;

namespace QuotaFloat;

internal static class FastGlyph
{
    internal static Geometry Bolt { get; } = CreateBolt();

    private static Geometry CreateBolt()
    {
        var bolt = Geometry.Parse("M 7.1,0 L 1,8.2 H 5.2 L 4.3,14 L 11,5.3 H 6.7 Z");
        bolt.Freeze();
        return bolt;
    }
}
