using Avalonia;
using Avalonia.Media;

namespace Darwinbots.Desktop.Controls;

/// <summary>One optical contact cue for one actual native flash in this frame. No simulation state.</summary>
internal readonly record struct MicroscopeContact(Point Center, double Radius, double Angle, bool Directional, IBrush Pigment, bool OpenSpark)
{
    // Fixed glass glints. The bow faces the measured shot velocity; there is no
    // invented travel direction for stationary contacts. The opposing rims allow
    // an impact to be seen on both pale native body pigment and a dark arena.
    private static readonly Geometry Bow = Geometry.Parse(
        "M .14,-.85 C .62,-.73 .96,-.45 1,-.07 C 1.03,.31 .78,.65 .36,.82 " +
        "M .07,-.64 C .47,-.56 .69,-.39 .75,-.18 M .75,.08 Q .70,.35 .53,.49 " +
        "M -.70,-.31 Q -.88,-.08 -.72,.19");
    private static readonly Geometry Still = Geometry.Parse(
        "M -.39,-.8 C .08,-1.04 .57,-.81 .78,-.50 M .84,-.29 Q 1,.17 .71,.55 " +
        "M .49,.71 C .12,.95 -.42,.87 -.66,.59 M -.82,.32 Q -.97,-.04 -.79,-.4");
    // A few separated strokes give normal-play energy impacts a brief
    // spark, not another halo around a body. Direction still comes only
    // from the native measured velocity; an undirected impact stays symmetric.
    private static readonly Geometry EnergySpark = Geometry.Parse(
        "M -.87,-.48 L -.53,-.26 M -.86,.48 L -.53,.27 " +
        "M .39,-.26 L .79,-.57 M .49,0 L .97,0 M .39,.27 L .81,.56");
    private static readonly Geometry StillEnergySpark = Geometry.Parse(
        "M -.64,-.64 L -.39,-.39 M .64,-.64 L .39,-.39 " +
        "M -.64,.64 L -.39,.39 M .64,.64 L .39,.39");
    private static readonly Pen RimShadow = new(new SolidColorBrush(Color.FromArgb(150,9,27,39)), .21);
    private static readonly Pen RimLight = new(new SolidColorBrush(Color.FromArgb(215,224,249,240)), .084);
    private static readonly IBrush Underlay = new SolidColorBrush(Color.FromArgb(185,22,39,43));
    private static readonly Pen CoreRim = new(new SolidColorBrush(Color.FromArgb(175,243,254,238)), .05);

    internal static MicroscopeContact At(Point start, float[] velocity, double xScale, double yScale,
        double nativeRadius, double zoom, IBrush pigment, bool openSpark)
    {
        var vx = velocity.Length >= 2 ? velocity[0]*xScale : 0;
        var vy = velocity.Length >= 2 ? velocity[1]*yScale : 0;
        var directed = double.IsFinite(vx) && double.IsFinite(vy) && vx*vx+vy*vy > .0001;
        var radius = Math.Clamp(nativeRadius*.64+5.6*Math.Sqrt(zoom),5,23);
        return new(start,radius,directed ? Math.Atan2(vy,vx) : 0,directed,pigment,openSpark);
    }

    internal void Draw(DrawingContext context)
    {
        var (sin,cos) = Math.SinCos(Angle);
        var transform = new Matrix(cos*Radius,sin*Radius,-sin*Radius,cos*Radius,Center.X,Center.Y);
        using var applied = context.PushTransform(transform);
        var crests = OpenSpark ? (Directional ? EnergySpark : StillEnergySpark) : (Directional ? Bow : Still);
        context.DrawGeometry(null,RimShadow,crests);
        context.DrawGeometry(null,RimLight,crests);
        // A compact core repeats the native typed colour at the *previous*
        // position, above opaque bodies. It never recolours an ordinary packet.
        context.DrawEllipse(Underlay,null,default,.35,.35);
        context.DrawEllipse(Pigment,CoreRim,default,.23,.23);
    }
}
