// Adapted from AkiR1n/ControllerHelper @ 405ac384 (v0.0.6-preview.2).
using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace D2X;

internal enum OrbSize
{
    Mini,
    Core,
    Hero
}

internal enum OrbState
{
    Connected,
    Direct,
    Waiting,
    NeedsAdmin,
    Paused
}

internal static class OrbGeometry
{
    internal static double RoundHalfUp(double value) => Math.Floor(value + 0.5);

    internal static PathGeometry FullCircle(double cx, double cy, double r, bool filled = true)
    {
        var geo = new PathGeometry();
        if (r <= 1e-6) return geo;
        var fig = new PathFigure
        {
            StartPoint = new Point(cx - r, cy),
            IsClosed = true,
            IsFilled = filled
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(cx + r, cy),
            Size = new Size(r, r),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(cx - r, cy),
            Size = new Size(r, r),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    internal static PathGeometry Crescent(double x1, double y1, double r1, double x2, double y2, double rCut)
    {
        const double eps = 1e-6;
        if (r1 <= eps) return new PathGeometry();

        double dx = x2 - x1;
        double dy = y2 - y1;
        double d = Math.Sqrt(dx * dx + dy * dy);

        // Input completely inside cutter (including coincident equal radii)
        if (d + r1 <= rCut + eps)
            return new PathGeometry();

        // Completely disjoint
        if (d >= r1 + rCut - eps)
            return FullCircle(x1, y1, r1, filled: true);

        // Cutter completely inside input -> full disc with EvenOdd hole
        if (d + rCut <= r1 + eps)
        {
            var outer = FullCircle(x1, y1, r1, filled: true);
            outer.FillRule = FillRule.EvenOdd;
            if (rCut > eps)
            {
                var hole = FullCircle(x2, y2, rCut, filled: true);
                MoveFigures(hole, outer);
            }
            return outer;
        }

        double a = (r1 * r1 - rCut * rCut + d * d) / (2.0 * d);
        double b = d - a;
        double h = Math.Sqrt(Math.Max(0.0, r1 * r1 - a * a));
        double ux = dx / d;
        double uy = dy / d;
        double mx = x1 + a * ux;
        double my = y1 + a * uy;

        // n = (-uy, ux): P = M + h*n, Q = M - h*n
        var p = new Point(mx - h * uy, my + h * ux);
        var q = new Point(mx + h * uy, my - h * ux);

        var geo = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = p,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = q,
            Size = new Size(r1, r1),
            IsLargeArc = a > 0,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = p,
            Size = new Size(rCut, rCut),
            IsLargeArc = b < 0,
            SweepDirection = SweepDirection.Counterclockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    internal static PathGeometry Band(double outer, double width, Func<double, PathGeometry> body)
    {
        if (width <= 0 || width >= outer) return body(outer);
        var g = body(outer);
        g.FillRule = FillRule.EvenOdd;
        var hole = body(outer - width);
        MoveFigures(hole, g);
        return g;
    }

    internal static PathGeometry CircleBand(double cx, double cy, double outerR, double innerR)
    {
        var g = FullCircle(cx, cy, outerR, filled: true);
        g.FillRule = FillRule.EvenOdd;
        if (innerR > 1e-6 && innerR < outerR)
            MoveFigures(FullCircle(cx, cy, innerR, filled: true), g);
        return g;
    }

    internal static PathGeometry Glint(Point c, double q, double delta, double halfDeg)
    {
        double t = Math.Atan2(ProtocolTheme.LightY, ProtocolTheme.LightX);
        double g = halfDeg * Math.PI / 180.0;
        double den = q * (1.0 - Math.Cos(g)) - delta;
        if (den <= 1e-6 || delta <= 0 || halfDeg <= 0 || halfDeg >= 90)
            return new PathGeometry();

        double s = (2.0 * q * delta - delta * delta) / (2.0 * den);
        double ri = q + s - delta;
        Point At(double a) => new(c.X + q * Math.Cos(a), c.Y + q * Math.Sin(a));

        var p = At(t - g);
        var fig = new PathFigure
        {
            StartPoint = p,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = At(t + g),
            Size = new Size(q, q),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = p,
            Size = new Size(ri, ri),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Counterclockwise
        });
        var path = new PathGeometry();
        path.Figures.Add(fig);
        return path;
    }

    internal static PathGeometry OpenArc(Point c, double r, double startDeg, double sweepDeg)
    {
        var g = new PathGeometry();
        if (sweepDeg <= 0.01) return g;
        double clamped = Math.Min(sweepDeg, 359.5);
        Point At(double deg)
        {
            double a = deg * Math.PI / 180.0;
            return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        }
        var f = new PathFigure
        {
            StartPoint = At(startDeg),
            IsClosed = false,
            IsFilled = false
        };
        f.Segments.Add(new ArcSegment
        {
            Point = At(startDeg + clamped),
            Size = new Size(r, r),
            IsLargeArc = clamped > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });
        g.Figures.Add(f);
        return g;
    }

    internal static PathGeometry MultiOpenArcs(Point c, double r, params (double StartDeg, double SweepDeg)[] arcs)
    {
        var g = new PathGeometry();
        foreach (var (start, sweep) in arcs)
        {
            var single = OpenArc(c, r, start, sweep);
            MoveFigures(single, g);
        }
        return g;
    }

    internal static PathGeometry Cross(double cx, double cy, double arm)
    {
        var geo = new PathGeometry();
        var d1 = new PathFigure { StartPoint = new Point(cx - arm, cy - arm), IsClosed = false, IsFilled = false };
        d1.Segments.Add(new LineSegment { Point = new Point(cx + arm, cy + arm) });
        var d2 = new PathFigure { StartPoint = new Point(cx + arm, cy - arm), IsClosed = false, IsFilled = false };
        d2.Segments.Add(new LineSegment { Point = new Point(cx - arm, cy + arm) });
        geo.Figures.Add(d1);
        geo.Figures.Add(d2);
        return geo;
    }

    internal static PathGeometry? OutputGlyphFill(OutputMode mode, Point o, bool isCore)
    {
        double scale = isCore ? 0.50 : 1.0;
        switch (mode)
        {
            case OutputMode.XInput:
            {
                var origin = new Point(o.X, o.Y - 0.45 * scale);
                var g = new PathGeometry { FillRule = FillRule.EvenOdd };
                AddPolygon(g, origin, scale,
                    (-10.0, 9.0), (-2.25, -10.0), (2.25, -10.0), (10.0, 9.0),
                    (6.25, 9.0), (4.55, 4.60), (-4.55, 4.60), (-6.25, 9.0));
                if (isCore)
                {
                    // Widened counter for crisp negative space at 100% Core scale
                    AddPolygon(g, origin, scale,
                        (-3.60, 1.55), (-0.85, -5.90), (0.85, -5.90), (3.60, 1.55));
                }
                else
                {
                    AddPolygon(g, origin, scale,
                        (-3.38, 1.55), (-0.45, -6.05), (0.45, -6.05), (3.38, 1.55));
                }
                return g;
            }
            case OutputMode.DS4:
            {
                double outerR = isCore ? 5.10 : 10.15;
                double innerR = isCore ? 3.45 : 7.05;
                return CircleBand(o.X, o.Y, outerR, innerR);
            }
            case OutputMode.DSE:
            {
                var origin = new Point(o.X + 0.55 * scale, o.Y);
                var g = new PathGeometry();
                AddPolygon(g, origin, scale,
                    (-7.2, -9.4), (7.2, -9.4), (7.2, -6.3), (-3.8, -6.3),
                    (-3.8, -1.65), (5.55, -1.65), (5.55, 1.45), (-3.8, 1.45),
                    (-3.8, 6.3), (7.2, 6.3), (7.2, 9.4), (-7.2, 9.4));
                return g;
            }
            case OutputMode.Keyboard:
            {
                var origin = new Point(o.X + 0.35 * scale, o.Y);
                var g = new PathGeometry();
                AddPolygon(g, origin, scale,
                    (-8.1, -9.4), (-4.7, -9.4), (-4.7, -0.85), (3.9, -9.4),
                    (8.4, -9.4), (0.15, -1.12), (8.75, 9.4), (4.32, 9.4),
                    (-2.25, 1.25), (-4.7, 3.68), (-4.7, 9.4), (-8.1, 9.4));
                return g;
            }
            default:
                return null;
        }
    }

    internal static PathGeometry? OutputGlyphStroke(OutputMode mode, Point o, bool isCore)
    {
        if (mode != OutputMode.DS5) return null;
        double scale = isCore ? 0.50 : 1.0;
        var origin = new Point(o.X, o.Y - 0.25 * scale);
        var g = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = new Point(origin.X, origin.Y - 10.4 * scale),
            IsClosed = true,
            IsFilled = false
        };
        fig.Segments.Add(new LineSegment { Point = new Point(origin.X + 10.15 * scale, origin.Y + 7.35 * scale) });
        fig.Segments.Add(new LineSegment { Point = new Point(origin.X - 10.15 * scale, origin.Y + 7.35 * scale) });
        g.Figures.Add(fig);
        return g;
    }

    internal static PathGeometry SwitchGlyph(Point center,bool core){
        var g=new PathGeometry{FillRule=FillRule.EvenOdd};
        double s=core?.5:1;
        foreach(int sign in new[]{-1,1}){
            double x=center.X+sign*5.9*s,y=center.Y+sign*2.8*s;
            MoveFigures(CircleBand(x,y,5.35*s,2.45*s),g);
        }
        return g;
    }

    static void AddPolygon(PathGeometry g, Point origin, double scale, params (double X, double Y)[] pts)
    {
        var f = new PathFigure
        {
            StartPoint = new Point(origin.X + pts[0].X * scale, origin.Y + pts[0].Y * scale),
            IsClosed = true,
            IsFilled = true
        };
        for (int i = 1; i < pts.Length; i++)
            f.Segments.Add(new LineSegment { Point = new Point(origin.X + pts[i].X * scale, origin.Y + pts[i].Y * scale) });
        g.Figures.Add(f);
    }

    static void MoveFigures(PathGeometry from, PathGeometry to)
    {
        while (from.Figures.Count > 0)
        {
            var f = from.Figures[0];
            from.Figures.RemoveAt(0);
            to.Figures.Add(f);
        }
    }
}

// Unified satin-enamel protocol orb swatch used in QuickFlyout (18), RadialOverlay (24), and Workbench (14).
internal sealed class ProtocolSwatch : Canvas
{
    readonly double diameter;
    readonly double directBandWidth;
    readonly bool withGlint;

    readonly XamlPath bodyPath;
    readonly XamlPath? glintPath;

    readonly PathGeometry solidGeo;
    readonly PathGeometry directGeo;
    readonly PathGeometry? glintGeo;

    (OutputMode Mode, string? Model, bool Dark)? lastKey;

    internal ProtocolSwatch(double diameter, double directBandWidth, bool withGlint = false)
    {
        this.diameter = diameter;
        this.directBandWidth = directBandWidth;
        this.withGlint = withGlint;

        Width = diameter;
        Height = diameter;
        UseLayoutRounding = false;
        IsHitTestVisible = false;

        double r = diameter * 0.5;
        var c = new Point(r, r);

        solidGeo = OrbGeometry.FullCircle(r, r, r, filled: true);
        directGeo = OrbGeometry.Band(r, directBandWidth, rad => OrbGeometry.FullCircle(r, r, rad, filled: true));

        bodyPath = new XamlPath
        {
            Width = diameter,
            Height = diameter,
            Stretch = Stretch.None,
            StrokeThickness = 0,
            IsHitTestVisible = false
        };
        Children.Add(bodyPath);

        if (withGlint)
        {
            glintGeo = OrbGeometry.Glint(c, r - 0.45, 0.80, 42.0);
            glintPath = new XamlPath
            {
                Width = diameter,
                Height = diameter,
                Stretch = Stretch.None,
                StrokeThickness = 0,
                Data = glintGeo,
                IsHitTestVisible = false
            };
            Children.Add(glintPath);
        }
    }

    internal void Update(OutputMode mode, string? model, bool dark)
    {
        var key = (mode, model, dark);
        if (lastKey == key) return;
        lastKey = key;

        double r = diameter * 0.5;
        var c = new Point(r, r);
        Color baseColor = ProtocolTheme.OutputColor(mode, model, false, false);
        Color hiColor = ProtocolTheme.OutputHiColor(mode, model, false, false);

        if (mode == OutputMode.Direct)
        {
            bodyPath.Data = directGeo;
            bodyPath.Fill = ProtocolTheme.CreateDirectBandBrush(c, r, baseColor, hiColor, dark);
            if (glintPath != null) glintPath.Visibility = Visibility.Collapsed;
        }
        else
        {
            bodyPath.Data = solidGeo;
            bodyPath.Fill = ProtocolTheme.CreateSwatchFaceBrush(c, r, baseColor, hiColor, false, dark);
            if (glintPath != null)
            {
                glintPath.Visibility = Visibility.Visible;
                glintPath.Fill = ProtocolTheme.CreateGlintBrush(hiColor, dark ? (byte)68 : (byte)54);
            }
        }
    }
}

internal sealed partial class DualCircleOrb : Grid
{
    sealed class StageHitOverlay : Grid
    {
        internal StageHitOverlay(double width, double height)
        {
            Width = width;
            Height = height;
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        InputSystemCursor? handCursor;
        internal void SetHandCursor(bool hand)
        {
            try
            {
                ProtectedCursor = hand ? (handCursor??=InputSystemCursor.Create(InputSystemCursorShape.Hand)) : null;
            }
            catch { }
        }
    }

    enum HitZone { None, Input, Output }

    static readonly UISettings UiSettings = new();
    static readonly AccessibilitySettings AccessSettings = new();

    readonly OrbSize size;
    readonly double canvasW, canvasH;

    // Live geometry metrics (fixed for Hero/Core; DPI-snapped for Mini)
    double ix, iy, ox, oy, orbR, cutR, directBandW, waitBandW;
    double miniBuiltScale = -1;
    XamlRoot? subscribedRoot;

    // Cached immutable geometries for current size/scale
    PathGeometry inCrescentGeo = null!;
    PathGeometry inWaitingGeo = null!;
    PathGeometry outSolidGeo = null!;
    PathGeometry outDirectGeo = null!;
    PathGeometry outWaitingGeo = null!;
    PathGeometry? inContactGeo, inGlintGeo, inGlintPulseGeo, outSolidGlintGeo, outDirectGlintGeo, outSolidPulseGlintGeo, outDirectPulseGlintGeo;
    readonly PathGeometry?[] inputFills=new PathGeometry?[6];
    PathGeometry? inputCross, pendingCross;
    readonly PathGeometry?[] outGlyphFills = new PathGeometry?[6];
    readonly PathGeometry?[] outGlyphStrokes = new PathGeometry?[6];

    // Persistent 10-layer paint stack (back to front)
    readonly Canvas stage;
    internal const int HeroWidth=174,HeroHeight=146,GlowExtent=192;
    internal Canvas Faces=>stage;
    internal readonly Canvas GlowPlane=new(){UseLayoutRounding=false,IsHitTestVisible=false};
    readonly Canvas inputFace=new(), outputFace=new();
    readonly Ellipse ripple=new(){StrokeThickness=2.4,IsHitTestVisible=false};
    internal int Ripples {get;private set;}
    internal int ClickEffects {get;private set;}
    internal bool RippleBehindOutput=>Canvas.GetZIndex(ripple)<Canvas.GetZIndex(outputFace);
    readonly LinearGradientBrush routeInk=new(){StartPoint=new(0,.5),EndPoint=new(1,.5)};
    readonly Color[] startColors=new Color[11];
    readonly GradientStop[] strip=new GradientStop[11];
    Ellipse? centerFill;
    long sweepStart;
    int paintDirection;
    bool renderingRoute;
    Color tintTo;
    internal bool SplitTint=>strip[0].Color!=strip[^1].Color;
    internal int SweepDirectionX {get;private set;}
    readonly Ellipse? inputGlow,outputGlow,previousGlow;
    readonly CompositeTransform inputPose=new(),outputPose=new();
    Point? pointerLocation;
    HitZone pressedZone;
    uint? captured;
    long lastFrame,swapStart;
    bool moving;
    double swapFrom,swapTo,swap,hoverIn,hoverOut,pressIn,pressOut;

    internal double FaceRadius=>orbR;
    internal event Action? LayoutSettled;
    double settledJoin=-1;
    internal double InputScale=>inputPose.ScaleX;
    internal double OutputScale=>outputPose.ScaleX;
    internal double Exchange=>swap;

    internal Point InputCenter=>new(ix+inputPose.TranslateX,iy+inputPose.TranslateY);
    internal Point OutputCenter=>new(ox+outputPose.TranslateX,oy+outputPose.TranslateY);
    internal Color? GlowPeak=>(outputGlow?.Fill as RadialGradientBrush)?.GradientStops.First(s=>s.Offset==.5).Color;
    internal bool SolidPair=>swap==0 && inBodyPath.Data!=inWaitingGeo && outBodyPath.Data==outSolidGeo;
    internal bool SingleRing=>swap==1 && inputFace.Opacity==0 && outBodyPath.Data==outDirectGeo && centerFill?.Opacity==0;
    internal bool HasGlow=>inputGlow?.Visibility==Visibility.Visible && outputGlow?.Visibility==Visibility.Visible;
    readonly XamlPath inBodyPath;
    readonly XamlPath? inContactPath, inGlintPath, inGlintPulsePath, inGlyphFillPath, inGlyphStrokePath;
    readonly XamlPath outBodyPath;
#if D2X_CHECKS
    internal bool OriginalBoostFaces(){
        if(inputFace.Children.Any(c=>c is Viewbox or TextBlock) ||
            outputFace.Children.Any(c=>c is Viewbox or TextBlock && c.Visibility==Visibility.Visible))return false;
        if(ClockOnOutput)return SingleRing;
        var expected=inputFills[(int)ProtocolColors.Family(model)];
        var input=expected!=null?inGlyphFillPath:inGlyphStrokePath;
        return input is {Opacity:1,Visibility:Visibility.Visible} && input.Data==(expected??inputCross) &&
            (outGlyphFillPath is {Opacity:1,Visibility:Visibility.Visible} && outGlyphFillPath.Data==outGlyphFills[(int)mode] ||
             outGlyphStrokePath is {Opacity:1,Visibility:Visibility.Visible} && outGlyphStrokePath.Data==outGlyphStrokes[(int)mode]);
    }
    internal bool PendingGlyph(OutputMode requested)=>mode==requested && ResolveState()==OrbState.NeedsAdmin &&
        (requested==OutputMode.DS5
            ? outGlyphStrokePath is {Visibility:Visibility.Visible,Opacity:1} && outGlyphStrokePath.Data==pendingCross
            : outGlyphFillPath is {Visibility:Visibility.Visible,Opacity:1} && outGlyphFillPath.Data==outGlyphFills[(int)OutputMode.DSE]);
    internal bool InputMatches(string device){
        var fill=inputFills[(int)ProtocolColors.Family(device)];
        return (inBodyPath.Fill as SolidColorBrush)?.Color==ProtocolTheme.InputColor(device,false,false) &&
            (fill!=null?inGlyphFillPath!.Visibility==Visibility.Visible && inGlyphFillPath.Data==fill:
                inGlyphStrokePath!.Visibility==Visibility.Visible && inGlyphStrokePath.Data==inputCross);
    }
#endif
    internal Color? OutputAccent=>outBodyPath.Fill==routeInk?strip[5].Color:(outBodyPath.Fill as SolidColorBrush)?.Color;
    readonly XamlPath? outGlintPath, outGlintPulsePath, outGlyphFillPath, outGlyphStrokePath;
    readonly StageHitOverlay? hitOverlay;

    // State
    string model = "";
    OutputMode mode = OutputMode.XInput;
    bool paused;
    bool waiting = true;
    bool needsAdmin;
    bool direct;
    int battery = -1;
    bool charging;
    bool managed;
    bool dark = true;
    bool stateApplied;

    (InputFamily Family, OutputMode Mode, OrbState State, bool Dark, bool HighContrast, double Scale, bool Ring)? lastPaletteKey;


    HitZone hoveredZone = HitZone.None;
    int pendingWheel;
    BoostConfirmation boost;
    long pulseStart;
    double pulseFrom,pulseAmplitude,pulseDuration,clockScale=1;
    bool clockRing;
    internal bool ClockOnOutput=>RingLayout && swap>=.5;
    internal event Action<int>? OverclockScrolled;
    internal event Action<bool>? BoostConfirmed;
    internal void PulseOverclockTick()=>StartClockPulse(.035,190);
    internal void PulseOverclockToggle(bool enabling)=>StartClockPulse(enabling?.12:-.12,395);
    void StartClockPulse(double amplitude,int ms){
        if(!MotionAllowed)return;
        clockRing=ClockOnOutput;
        pulseFrom=clockScale-1;
        pulseAmplitude=amplitude;
        pulseDuration=ms;
        pulseStart=Stopwatch.GetTimestamp();
        StartPose();
    }
    void ResetOverclockMotion(){
        CancelBoost(true);
        pulseStart=0;
        clockScale=1;
    }
    internal static double ClockPulse(double t){
        if(t<=0 || t>=1)return 0;
        return t<.27?Math.Sin(t/.27*Math.PI/2):Math.Cos((t-.27)/.73*Math.PI*1.65)*Math.Pow((1-t)/.73,2);
    }
    internal static double PulseOffset(double t,double from,double amplitude){
        var pulse=ClockPulse(t);
        return t<.27?from+(amplitude-from)*pulse:amplitude*pulse;
    }
    long lastPulseTick;

    internal event Action? InputClicked;
    internal event Action? PauseClicked;
    internal event Action? OutputClicked;
    internal event Action? AutomationClicked,OptionsClicked,RefreshClicked;
    readonly TextBlock autoLabel=new(){FontSize=17,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
        Width=66,Height=28,TextAlignment=TextAlignment.Center,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    int autoVersion;
    internal string AutoText=>autoLabel.Visibility==Visibility.Visible?autoLabel.Text:"";
    internal async void ShowAuto(bool automatic){
        if(size!=OrbSize.Hero || !IsLoaded)return;
        CancelBoost();
        int version=++autoVersion;
        autoLabel.Text=automatic?"Auto":"Off";
        autoLabel.Visibility=Visibility.Visible;
        PaintAuto();
        void Fade(UIElement target,float start,float end){
            var v=ElementCompositionPreview.GetElementVisual(target);
            v.StopAnimation("Opacity");v.Opacity=end;
            if(!MotionAllowed)return;
            using var ease=v.Compositor.CreateCubicBezierEasingFunction(new(.3f,0),new(.2f,1));
            using var fade=v.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0,start);fade.InsertKeyFrame(1,end,ease);
            fade.Duration=TimeSpan.FromMilliseconds(135);
            v.StartAnimation("Opacity",fade);
        }
        void Cross(bool enter){
            foreach(var glyph in new[]{outGlyphFillPath!,outGlyphStrokePath!})Fade(glyph,enter?1:0,enter?0:1);
            Fade(autoLabel,enter?0:1,enter?1:0);
        }
        Cross(true);
        await System.Threading.Tasks.Task.Delay(800);
        if(version!=autoVersion)return;
        Cross(false);
        await System.Threading.Tasks.Task.Delay(145);
        if(version==autoVersion)ClearAuto();
    }
    void PaintAuto(){
        if(autoLabel.Visibility!=Visibility.Visible)return;
        Canvas.SetLeft(autoLabel,ox-33);Canvas.SetTop(autoLabel,oy-12);
        autoLabel.Foreground=outBodyPath.Data==outDirectGeo || outBodyPath.Data==outWaitingGeo || AccessSettings.HighContrast?
            (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"]:new SolidColorBrush(Microsoft.UI.Colors.White);
    }
    void ClearAuto(){
        if(autoLabel.Visibility!=Visibility.Visible)return;
        autoVersion++;autoLabel.Visibility=Visibility.Collapsed;
        SetCompositionOpacity(outGlyphFillPath,1);SetCompositionOpacity(outGlyphStrokePath,1);
    }
    internal event Action<int>? ModeScrolled;

    internal DualCircleOrb(OrbSize size = OrbSize.Hero)
    {
        this.size = size;
        switch (size)
        {
            case OrbSize.Mini:
                canvasW = 24;
                canvasH = 24;
                break;
            case OrbSize.Core:
                canvasW = 64;
                canvasH = 56;
                break;
            default:
                canvasW = HeroWidth;
                canvasH = HeroHeight;
                break;
        }

        Width = canvasW;
        Height = canvasH;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        stage = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            UseLayoutRounding = false,
            IsHitTestVisible = false
        };
        Children.Add(stage);
        foreach(var face in new[]{inputFace,outputFace}){
            face.Width=canvasW;face.Height=canvasH;
            face.UseLayoutRounding=false;
        }

        if(size==OrbSize.Hero){
            inputGlow=new Ellipse{IsHitTestVisible=false};
            outputGlow=new Ellipse{IsHitTestVisible=false};
            previousGlow=new Ellipse{IsHitTestVisible=false,Opacity=0};
            GlowPlane.Width=canvasW;GlowPlane.Height=canvasH;
            // RenderTargetBitmap fits the ink bounds, NOT the Canvas layout box.
            // Pin both bounds around (87,73). The direct halo reaches 62*1.48.
            stage.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var pad=new Rectangle{Width=GlowExtent,Height=GlowExtent,Fill=stage.Background,IsHitTestVisible=false};
            Canvas.SetLeft(pad,(HeroWidth-GlowExtent)*.5);
            Canvas.SetTop(pad,(HeroHeight-GlowExtent)*.5);
            GlowPlane.Children.Add(pad);
            GlowPlane.Children.Add(inputGlow);
            GlowPlane.Children.Add(previousGlow);
            GlowPlane.Children.Add(outputGlow);
            Children.Insert(0,GlowPlane);
            inputFace.RenderTransform=inputPose;
            outputFace.RenderTransform=outputPose;
        }

        // Layer 3: Input body (filled crescent or EvenOdd cut waiting band; NO stroke)
        inBodyPath = MakeFilledLayer();
        stage.Children.Add(inputFace);
        inputFace.Children.Add(inBodyPath);

        // Layer 4: Input modeling (Hero contact shade + Hero/Core convex glint + Hero pulse)
        if (size == OrbSize.Hero)
        {
            inContactPath = MakeFilledLayer();
            inputFace.Children.Add(inContactPath);
        }
        if (size != OrbSize.Mini)
        {
            inGlintPath = MakeFilledLayer();
            inputFace.Children.Add(inGlintPath);
            if (size == OrbSize.Hero)
            {
                inGlintPulsePath = MakeFilledLayer();
                inputFace.Children.Add(inGlintPulsePath);
            }

            // Layer 5: Input vector × (no shadow, clean clearance to cut)
            inGlyphFillPath=MakeFilledLayer();
            inGlyphStrokePath=MakeStrokedLayer(size==OrbSize.Hero?3.2:1.75);
            inputFace.Children.Add(inGlyphFillPath);
            inputFace.Children.Add(inGlyphStrokePath);
        }

        // Layer 6: Output body (filled circle or EvenOdd annulus; NO stroke)
        outBodyPath = MakeFilledLayer();
        if(size==OrbSize.Hero){
            // WinUI rounds the cached Path ink bounds at fractional Viewbox scales.
            // Pad the raster surface, not the circle or its hit target.
            outBodyPath.Stroke=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            outBodyPath.StrokeThickness=4;
            outBodyPath.UseLayoutRounding=false;
        }
        stage.Children.Add(outputFace);
        outputFace.Children.Add(outBodyPath);

        // Layer 7 & 8: Output modeling + crisp geometric vector inlays
        if (size != OrbSize.Mini)
        {
            outGlintPath = MakeFilledLayer();
            outputFace.Children.Add(outGlintPath);
            if (size == OrbSize.Hero)
            {
                outGlintPulsePath = MakeFilledLayer();
                outputFace.Children.Add(outGlintPulsePath);
                for(int i=0;i<strip.Length;i++){
                    strip[i]=new GradientStop{Offset=i/(strip.Length-1d)};
                    routeInk.GradientStops.Add(strip[i]);
                }
                centerFill=new Ellipse{Fill=routeInk,Opacity=0,IsHitTestVisible=false};
                outputFace.Children.Insert(1,centerFill);
            }

            outGlyphFillPath = MakeFilledLayer();
            outGlyphStrokePath = new XamlPath
            {
                Width = canvasW,
                Height = canvasH,
                Stretch = Stretch.None,
                Fill = null,
                StrokeThickness = size == OrbSize.Hero ? 3.0 : 1.65,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            outputFace.Children.Add(outGlyphFillPath);
            outputFace.Children.Add(outGlyphStrokePath);
            if(size==OrbSize.Hero)outputFace.Children.Add(autoLabel);
        }

        // Layer 9: Hero analytic pointer hit overlay (Output priority including Direct hole; neutral gap)
        if (size == OrbSize.Hero)
        {
            Canvas.SetZIndex(outputFace,2);
            stage.Children.Add(ripple);
            SetCompositionOpacity(ripple,0);
            hitOverlay = new StageHitOverlay(canvasW, canvasH);
            Canvas.SetZIndex(hitOverlay,4);
            hitOverlay.PointerEntered += OnStagePointerMoved;
            hitOverlay.PointerMoved += OnStagePointerMoved;
            hitOverlay.PointerReleased += OnStagePointerReleased;
            hitOverlay.PointerCanceled += OnPointerLost;
            hitOverlay.PointerCaptureLost += OnPointerLost;
            hitOverlay.PointerExited += OnStagePointerExited;
            hitOverlay.PointerPressed += OnStagePointerPressed;
            hitOverlay.PointerWheelChanged += OnWheelChanged;
            Children.Add(hitOverlay);

            InitHeroGlintOpacities();
        }

        BuildGeometry(scale: 1.0);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        ApplyAll(force: true);
    }

    XamlPath MakeFilledLayer() => new()
    {
        Width = canvasW,
        Height = canvasH,
        Stretch = Stretch.None,
        Stroke = null,
        StrokeThickness = 0,
        IsHitTestVisible = false
    };

    XamlPath MakeStrokedLayer(double thickness) => new()
    {
        Width = canvasW,
        Height = canvasH,
        Stretch = Stretch.None,
        Fill = null,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        IsHitTestVisible = false
    };

    static readonly bool StaticCapture = App.Testing && !App.GalleryMode && !Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "--orb-motion");
    internal long LastPulse => lastPulseTick;

    void InitHeroGlintOpacities()
    {
        if (StaticCapture)
        {
            if (inGlintPath != null) inGlintPath.Opacity = 0.85;
            if (outGlintPath != null) outGlintPath.Opacity = 0.85;
            if (inGlintPulsePath != null) inGlintPulsePath.Opacity = 0.0;
            if (outGlintPulsePath != null) outGlintPulsePath.Opacity = 0.0;
            return;
        }
        SetCompositionOpacity(inBodyPath, .85f);
        SetCompositionOpacity(outBodyPath, .85f);
        SetCompositionOpacity(inGlintPulsePath, 0.0f);
        SetCompositionOpacity(outGlintPulsePath, 0.0f);
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (size == OrbSize.Hero && !StaticCapture){
            InitHeroGlintOpacities();

        }

        if (size == OrbSize.Mini && XamlRoot != null)
        {
            if (subscribedRoot != null) subscribedRoot.Changed -= OnXamlRootChanged;
            subscribedRoot = XamlRoot;
            subscribedRoot.Changed += OnXamlRootChanged;
            double s = XamlRoot.RasterizationScale;
            if (Math.Abs(s - miniBuiltScale) > 0.001)
            {
                BuildGeometry(s);
                ApplyAll(force: true);
            }
        }
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (subscribedRoot != null)
        {
            subscribedRoot.Changed -= OnXamlRootChanged;
            subscribedRoot = null;
        }
        StopAllMotion();
    }

    void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (size != OrbSize.Mini) return;
        double s = sender.RasterizationScale;
        if (Math.Abs(s - miniBuiltScale) > 0.001)
        {
            BuildGeometry(s);
            ApplyAll(force: true);
        }
    }

    void BuildGeometry(double scale)
    {
        if (size == OrbSize.Mini)
        {
            scale = scale > 0.2 ? scale : 1.0;
            miniBuiltScale = scale;
            double nPx = OrbGeometry.RoundHalfUp(24.0 * scale);
            double aPx = OrbGeometry.RoundHalfUp(8.0 * scale);
            double rPx = OrbGeometry.RoundHalfUp(7.0 * scale);
            double kPx = rPx + Math.Max(1.75, rPx / 4.0);
            double directPx = Math.Max(2.0, OrbGeometry.RoundHalfUp(2.0 * 2.50 * scale) / 2.0);
            double waitPx = Math.Max(1.5, OrbGeometry.RoundHalfUp(2.0 * 1.75 * scale) / 2.0);

            ix = aPx / scale;
            iy = aPx / scale;
            ox = (nPx - aPx) / scale;
            oy = (nPx - aPx) / scale;
            orbR = rPx / scale;
            cutR = kPx / scale;
            directBandW = directPx / scale;
            waitBandW = waitPx / scale;
        }
        else if (size == OrbSize.Core)
        {
            ix = 23.20;
            iy = 19.68;
            ox = 40.80;
            oy = 36.32;
            orbR = 15.84;
            cutR = 19.20;
            directBandW = 3.20;
            waitBandW = 2.00;
        }
        else // Hero
        {
            ix = 68;
            iy = 54;
            ox = 106;
            oy = 92;
            orbR = 35;
            cutR = 39;
            ripple.Width=ripple.Height=2*orbR;
            directBandW = 5.40;
            waitBandW = 3.00;
        }

        var inPt = new Point(ix, iy);
        var outPt = new Point(ox, oy);

        inCrescentGeo = OrbGeometry.Crescent(ix, iy, orbR, ox, oy, cutR);
        inWaitingGeo = OrbGeometry.Band(orbR, waitBandW, r => OrbGeometry.Crescent(ix, iy, r, ox, oy, cutR));
        outSolidGeo = OrbGeometry.FullCircle(ox, oy, orbR, filled: true);
        outDirectGeo = OrbGeometry.Band(orbR, directBandW, r => OrbGeometry.FullCircle(ox, oy, r, filled: true));
        outWaitingGeo = OrbGeometry.Band(orbR, waitBandW, r => OrbGeometry.FullCircle(ox, oy, r, filled: true));

        if (size == OrbSize.Hero)
        {
            double hole=orbR-directBandW+.35;
            centerFill!.Width=centerFill.Height=2*hole;
            Canvas.SetLeft(centerFill,ox-hole);
            Canvas.SetTop(centerFill,oy-hole);
            void PlaceGlow(Ellipse glow,CompositeTransform pose,double x,double y){
                const double radius=62;
                glow.Width=glow.Height=radius*2;
                Canvas.SetLeft(glow,x-radius);
                Canvas.SetTop(glow,y-radius);
                pose.CenterX=x;pose.CenterY=y;
                glow.RenderTransform=new CompositeTransform{CenterX=radius,CenterY=radius};
            }
            PlaceGlow(inputGlow!,inputPose,ix,iy);
            PlaceGlow(previousGlow!,outputPose,ox,oy);
            PlaceGlow(outputGlow!,outputPose,ox,oy);

            // Subtle Hero rear-face occlusion shade inside the surviving crescent
            inContactGeo = OrbGeometry.Crescent(ix, iy, orbR - 0.35, ox, oy, cutR + 0.35);
            inContactPath!.Data = inContactGeo;

            // Tapered convex glints (never entering the concave cutout; dedicated instances per Path!)
            inGlintGeo = OrbGeometry.Glint(inPt, orbR - 0.58, 1.25, 48.0);
            inGlintPulseGeo = OrbGeometry.Crescent(ix, iy, orbR, ox, oy, cutR);
            outSolidPulseGlintGeo = OrbGeometry.FullCircle(ox, oy, orbR, filled: true);
            outDirectPulseGlintGeo = OrbGeometry.Band(orbR, directBandW, r => OrbGeometry.FullCircle(ox, oy, r, filled: true));
            inGlintPath!.Data = inGlintGeo;
            inGlintPulsePath!.Data = inGlintPulseGeo;


        }
        else if (size == OrbSize.Core)
        {
            inGlintGeo = OrbGeometry.Glint(inPt, orbR - 0.45, 0.90, 43.0);
            outSolidGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.45, 0.90, 43.0);
            outDirectGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.40, 0.72, 41.0);
            inGlintPath!.Data = inGlintGeo;
        }

        if (size != OrbSize.Mini)
        {
            double dx = ox - ix, dy = oy - iy;
            double d = Math.Sqrt(dx * dx + dy * dy);
            double ux = dx / d, uy = dy / d;
            double shift = size == OrbSize.Hero ? 0 : 3.20;
            double arm = size == OrbSize.Hero ? 8.10 : 3.70;
            bool isCore = size == OrbSize.Core;
            var inputPt=new Point(ix-shift*ux,iy-shift*uy);
            inputCross=OrbGeometry.Cross(inputPt.X,inputPt.Y,arm);
            pendingCross=OrbGeometry.Cross(outPt.X,outPt.Y,arm);
            inputFills[(int)InputFamily.Edge]=OrbGeometry.OutputGlyphFill(OutputMode.DSE,inputPt,isCore);
            inputFills[(int)InputFamily.DS4]=OrbGeometry.OutputGlyphFill(OutputMode.DS4,inputPt,isCore);
            inputFills[(int)InputFamily.Xbox]=OrbGeometry.OutputGlyphFill(OutputMode.XInput,inputPt,isCore);
            inputFills[(int)InputFamily.Switch]=OrbGeometry.SwitchGlyph(inputPt,isCore);
            for (int i = 0; i < ProtocolTheme.AllModes.Length; i++)
            {
                var m = ProtocolTheme.AllModes[i];
                outGlyphFills[(int)m] = OrbGeometry.OutputGlyphFill(m, outPt, isCore);
                outGlyphStrokes[(int)m] = OrbGeometry.OutputGlyphStroke(m, outPt, isCore);
            }
        }
    }

    bool restoring;
    internal void Update(Status s, bool paused, bool dark)
    {
        bool isDirect = !paused && s.Released;
        bool pending = !paused && s.NeedsAdmin;
        bool isWaiting = !paused && !s.Released && !pending && (s.Raw == null || s.Mode == OutputMode.Direct);
        int bat = !paused && !s.Released && s.Raw is Frame f ? f.Battery : -1;
        bool isCharging = !paused && !s.Released && s.Raw is Frame f2 && f2.Charging;
        Update(
            s.Model,
            s.DisplayMode,
            paused,
            isWaiting,
            isDirect,
            bat,
            isCharging,
            !paused && s.Managed,
            dark,pending);
    }

    internal void Update(
        string? model,
        OutputMode mode,
        bool paused,
        bool waiting,
        bool direct,
        int battery = -1,
        bool charging = false,
        bool managed = false,
        bool dark = true,
        bool needsAdmin = false)
    {
        string nextModel = model ?? "";
        if (stateApplied &&
            this.model == nextModel &&
            this.mode == mode &&
            this.paused == paused &&
            this.waiting == waiting &&
            this.needsAdmin == needsAdmin &&
            this.direct == direct &&
            this.battery == battery &&
            this.charging == charging &&
            this.managed == managed &&
            this.dark == dark)
        {
            return;
        }


        // A theme reveal already covers the previous light. Do not sweep a
        // second time or let a previous protocol glow bleed into the new theme.
        if(stateApplied && size==OrbSize.Hero && (this.paused!=paused || this.waiting!=waiting || this.needsAdmin!=needsAdmin ||
            this.model!=nextModel || this.mode!=mode || this.direct!=direct || this.dark!=dark))CancelBoost(true);
        if(stateApplied && this.paused && !paused)restoring=true;
        bool themeChange=stateApplied && this.dark!=dark && size==OrbSize.Hero;
        if(themeChange)StopSweep();
        stateApplied = true;
        this.model = nextModel;
        this.mode = mode;
        this.paused = paused;
        this.waiting = waiting;
        this.needsAdmin = needsAdmin;
        this.direct = direct;
        this.battery = battery;
        this.charging = charging;
        this.managed = managed;
        this.dark = dark;

        ApplyAll(force: false);
        if(!waiting && !paused)restoring=false;
        if(themeChange)StopSweep();
    }

    OrbState ResolveState() =>
        paused ? OrbState.Paused
        : needsAdmin ? OrbState.NeedsAdmin
        : waiting ? OrbState.Waiting
        : direct || mode == OutputMode.Direct ? OrbState.Direct
        : OrbState.Connected;

    bool RingLayout=>ResolveState()==OrbState.Direct || paused && direct;
    void ApplyAll(bool force)
    {
        OrbState state = ResolveState();
        var family=ProtocolColors.Family(model);
        bool hc = AccessSettings.HighContrast;
        double scaleKey = size == OrbSize.Mini ? miniBuiltScale : 1.0;

        var palKey = (family, mode, state, dark, hc, scaleKey, RingLayout);
        if (force || lastPaletteKey != palKey)
        {
            var prior=lastPaletteKey?.State;
            if(lastPaletteKey?.Ring!=RingLayout){
                ResetOverclockMotion();
                if(hoveredZone==HitZone.Output)RefreshCursorHint();
            }
            lastPaletteKey = palKey;
            ApplyPaletteAndShapes(state, hc, prior);
            if(size==OrbSize.Hero){
                if(paused || restoring){
                    StopSweep();
                    swap=swapTo=RingLayout?1:0;
                    swapStart=bounceStart=0;
                    OutputLift=0;
                }else ExchangeTo(state==OrbState.Direct);
                Pose();
            }
        }
        // The battery and HidHide can change without a palette change.
        UpdateAccessibilityLabel(state);


    }

    void ApplyPaletteAndShapes(OrbState state, bool hc, OrbState? prior)
    {
        bool isWaiting=state==OrbState.Waiting;
        bool isDirect=RingLayout;

        bool isPaused=state==OrbState.Paused;
        if (hc)
        {
            Brush fg = (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"];
            Brush bg = (Brush)Application.Current.Resources["SystemControlBackgroundChromeMediumLowBrush"];

            StopSweep();
            inBodyPath.Data = isWaiting ? inWaitingGeo : inCrescentGeo;
            inBodyPath.Fill = fg;
            outBodyPath.Data = isWaiting ? outWaitingGeo : isDirect ? outDirectGeo : outSolidGeo;
            outBodyPath.Fill = fg;


            if(size==OrbSize.Hero)SetPauseLight(false,false);
            if (inContactPath != null) inContactPath.Visibility = Visibility.Collapsed;
            if (inGlintPath != null) inGlintPath.Visibility = Visibility.Collapsed;
            if (outGlintPath != null) outGlintPath.Visibility = Visibility.Collapsed;
            if (inGlintPulsePath != null) inGlintPulsePath.Visibility = Visibility.Collapsed;
            if (outGlintPulsePath != null) outGlintPulsePath.Visibility = Visibility.Collapsed;

            ApplyGlyphs(state, bg);
            return;
        }

        var input=ProtocolTheme.InputColor(model,isPaused,isWaiting);
        var output=isDirect?input:ProtocolTheme.OutputColor(mode,model,isPaused,isWaiting || needsAdmin);
        inBodyPath.Data=isWaiting?inWaitingGeo:inCrescentGeo;
        outBodyPath.Data=isWaiting?outWaitingGeo:isDirect?outDirectGeo:outSolidGeo;
        inBodyPath.Fill=new SolidColorBrush(input);
        if(size!=OrbSize.Hero)outBodyPath.Fill=new SolidColorBrush(output);
        if(size==OrbSize.Hero){
            bool lit=state is OrbState.Connected or OrbState.Direct;
            bool fade=!restoring && MotionAllowed && lit && outBodyPath.Fill==routeInk && outputGlow!.Visibility==Visibility.Visible;
            if(!fade){
                StopSweep();
                tintTo=output;
                foreach(var stop in strip)stop.Color=output;
                glowMix=1;
            }else if(tintTo!=output){
                int dir=SweepDirectionX!=0?SweepDirectionX:
                    (lastSweepDirection!=0 && Stopwatch.GetElapsedTime(lastSweepAt).TotalMilliseconds<2000?lastSweepDirection:1);
                BeginBlend(output,dir);
            }
            outBodyPath.Fill=routeInk;

            // Keep the last colored brushes alive while pausing. Repeated status
            // samples (including the released device) must not restart the fade.
            bool ease=state==OrbState.Paused || lit && (restoring || prior==OrbState.Paused || pauseLightRunning);
            SetPauseLight(lit,ease);
            if(lit){
                inputGlow!.Fill=CreateGlow(input,dark);
                outputGlow!.Fill=CreateGlow(output,dark,isDirect);
                if(!renderingRoute)previousGlow!.Fill=null;
            }
            inContactPath!.Visibility=state==OrbState.Connected?Visibility.Visible:Visibility.Collapsed;
            inContactPath.Fill=ProtocolTheme.CreateContactShadeBrush(new Point(ox,oy),cutR,dark);
            inGlintPath!.Visibility=outGlintPath!.Visibility=Visibility.Collapsed;
            inGlintPulsePath!.Visibility=outGlintPulsePath!.Visibility=isWaiting || needsAdmin?Visibility.Collapsed:Visibility.Visible;
            // A uniform tint keeps the original pulse timing without a specular highlight.
            inGlintPulsePath.Fill=new SolidColorBrush(ProtocolTheme.InputHiColor(model,isPaused,isWaiting));
            outGlintPulsePath.Fill=new SolidColorBrush(ProtocolTheme.OutputHiColor(mode,model,isPaused,isWaiting));
            outGlintPulsePath.Data=isDirect?outDirectPulseGlintGeo:outSolidPulseGlintGeo;
        }
        ApplyGlyphs(state,new SolidColorBrush(Microsoft.UI.Colors.White));
    }

    void ApplyGlyphs(OrbState state, Brush glyphBrush)
    {
        PaintAuto();
        if (size == OrbSize.Mini) return;

        var fill=inputFills[(int)ProtocolColors.Family(model)];
        inGlyphFillPath!.Data=fill;
        inGlyphFillPath.Fill=glyphBrush;
        inGlyphStrokePath!.Data=inputCross;
        inGlyphStrokePath.Stroke=glyphBrush;
        inGlyphFillPath.Visibility=state!=OrbState.Waiting && fill!=null?Visibility.Visible:Visibility.Collapsed;
        inGlyphStrokePath.Visibility=state!=OrbState.Waiting && fill==null?Visibility.Visible:Visibility.Collapsed;

        bool showOutputGlyph = state is OrbState.Connected or OrbState.Paused or OrbState.NeedsAdmin && mode != OutputMode.Direct;
        var fillGeo = showOutputGlyph ? outGlyphFills[(int)mode] : null;
        var strokeGeo = needsAdmin && mode==OutputMode.DS5 ? pendingCross : showOutputGlyph ? outGlyphStrokes[(int)mode] : null;

        outGlyphFillPath!.Visibility = fillGeo != null ? Visibility.Visible : Visibility.Collapsed;
        if (fillGeo != null)
        {
            outGlyphFillPath.Data = fillGeo;
            outGlyphFillPath.Fill = glyphBrush;
        }

        outGlyphStrokePath!.Visibility = strokeGeo != null ? Visibility.Visible : Visibility.Collapsed;
        if (strokeGeo != null)
        {
            outGlyphStrokePath.Data = strokeGeo;
            outGlyphStrokePath.Stroke = glyphBrush;
        }
    }

    static RadialGradientBrush CreateGlow(Color tint,bool dark,bool hollow=false){
        var glow=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
        tint=ProtocolTheme.Glow(tint,dark);
        byte alpha=dark?(byte)142:(byte)108;
        glow.GradientStops.Add(new GradientStop{Offset=0,Color=ProtocolTheme.WithAlpha(tint,hollow?(byte)0:alpha)});
        if(hollow)glow.GradientStops.Add(new GradientStop{Offset=.3,Color=ProtocolTheme.WithAlpha(tint,0)});
        glow.GradientStops.Add(new GradientStop{Offset=.5,Color=ProtocolTheme.WithAlpha(tint,alpha)});
        foreach(double t in new[]{.58,.66,.74,.82,.90,.96}){
            double weight=1-SmoothStep((t-.5)*2);
            glow.GradientStops.Add(new GradientStop{Offset=t,Color=ProtocolTheme.WithAlpha(tint,(byte)Math.Round(alpha*weight))});
        }
        glow.GradientStops.Add(new GradientStop{Offset=1,Color=ProtocolTheme.WithAlpha(tint,0)});
        return glow;
    }

    void UpdateAccessibilityLabel(OrbState state)
    {
        string inName = string.IsNullOrEmpty(model) ? "未连接手柄" : model;
        string outName = state switch
        {
            OrbState.Paused => "已暂停",
            OrbState.Waiting => "等待连接",
            OrbState.NeedsAdmin => mode+" 未就绪 · 需要管理员权限",
            OrbState.Direct => "原生直连",
            _ => ProtocolTheme.OutputFullName(mode)
        };
        string extra = state == OrbState.Connected && battery >= 0 ? $" · 电量 {battery}%" : "";
        if (state == OrbState.Connected && charging) extra += " · 充电中";
        if (state == OrbState.Connected && managed) extra += " · HidHide 已接管";
        AutomationProperties.SetName(this, $"{inName} → {outName}{extra}"+BoostHint);
    }

    // ---- Motion: Restrained Glint Pulses & Hover Brightening (Zero Silhouette Shift) ----

    bool MotionAllowed => size == OrbSize.Hero && !StaticCapture && IsLoaded && UiSettings.AnimationsEnabled && !AccessSettings.HighContrast;

    int lastSweepDirection;
    long lastSweepAt;
    // Each sample starts at its displayed color, even if another detent arrives mid-frame.
    internal void Sweep(int direction){
        CancelBoost(true);
        if(!MotionAllowed || direction==0)return;
        SweepDirectionX=Math.Sign(direction);
        lastSweepDirection=SweepDirectionX;
        lastSweepAt=Stopwatch.GetTimestamp();
        if(!renderingRoute)BeginBlend(tintTo,SweepDirectionX);
    }
    void BeginBlend(Color target,int direction){
        for(int i=0;i<strip.Length;i++)startColors[i]=strip[i].Color;
        previousGlow!.Fill=CreateGlow(startColors[5],dark,swap>.65);
        glowMix=0;
        tintTo=target;
        paintDirection=SweepDirectionX=direction;
        sweepStart=Stopwatch.GetTimestamp();
        if(renderingRoute)return;
        renderingRoute=true;
        CompositionTarget.Rendering+=AnimateSweep;
    }
    static double SmoothStep(double t){
        t=Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }
    void AnimateSweep(object? sender,object args){
        double t=Stopwatch.GetElapsedTime(sweepStart).TotalMilliseconds/280;
        if(!MotionAllowed || t>=1){StopSweep();return;}
        // One continuous color front, with a soft highlight at the blend itself.
        double progress=SmoothStep(t);
        for(int i=0;i<strip.Length;i++){
            double x=i/(strip.Length-1d);
            if(paintDirection<0)x=1-x;
            double phase=SmoothStep((t-.48*x)/.52);
            double mix=.8*phase+.2*progress;
            var tone=ProtocolTheme.Mix(startColors[i],tintTo,mix);
            strip[i].Color=ProtocolTheme.Mix(tone,Microsoft.UI.Colors.White,.34*phase*(1-phase));
        }
        glowMix=progress;
        GlowOpacity();
    }
    void StopSweep(){
        if(!renderingRoute)return;
        CompositionTarget.Rendering-=AnimateSweep;
        renderingRoute=false;
        foreach(var stop in strip)stop.Color=tintTo;
        glowMix=1;
        GlowOpacity();
        SweepDirectionX=0;
    }

    long bounceStart;
    double bounceFrom;
    internal double OutputLift {get;private set;}
    internal void BounceOutput(){
        if(!MotionAllowed)return;
        bounceFrom=OutputLift;
        bounceStart=Stopwatch.GetTimestamp();
        if(outGlintPulsePath is {Visibility:Visibility.Visible})
            PlayGlintPulse(outGlintPulsePath,0,210);
        StartPose();
    }
    internal void FireSignalPulse(bool forwardOutput = true)
    {
        if (!MotionAllowed) return;
        long now = Environment.TickCount64;
        if (now - lastPulseTick < 120) return;
        lastPulseTick = now;
        if (inGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(inGlintPulsePath, delayMs: 0, durationMs: 180);
        if (forwardOutput && outGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(outGlintPulsePath, delayMs: 55, durationMs: 180);
    }

    internal void TriggerRumbleShake(int durationMs = 180)
    {
        if (!MotionAllowed) return;
        if (outGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(outGlintPulsePath, delayMs: 0, durationMs: Math.Clamp(durationMs, 100, 260));
    }

    static void PlayGlintPulse(UIElement overlay, int delayMs, int durationMs)
    {
        var v = ElementCompositionPreview.GetElementVisual(overlay);
        v.StopAnimation("Opacity");
        v.Opacity = 0f;

        using var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0.0f, 0.0f);
        a.InsertKeyFrame(Math.Clamp(40f / durationMs, 0.1f, 0.5f), 0.45f);
        a.InsertKeyFrame(1.0f, 0.0f);
        if (delayMs > 0)
        {
            a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        a.Duration = TimeSpan.FromMilliseconds(durationMs);
        v.StartAnimation("Opacity", a);
    }

    void AnimateHoverGlint(UIElement? glint, bool active)
    {
        if (glint == null || !MotionAllowed) return;
        // Pose drives both parts of the output face with the same hover sample.
        if(glint==outGlintPath)return;
        var v = ElementCompositionPreview.GetElementVisual(inBodyPath);
        using var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1.0f, active ? 1.0f : .85f);
        a.Duration = TimeSpan.FromMilliseconds(100);
        v.StartAnimation("Opacity", a);
    }

    void StopAllMotion()
    {
        ClearAuto();
        ResetOverclockMotion();
        if(pendingWheel!=0){CompositionTarget.Rendering-=FlushWheel;pendingWheel=0;}
        if(size!=OrbSize.Hero)return;
        CancelPointer();
        hitOverlay?.ReleasePointerCaptures();
        pointerLocation=null;
        hoveredZone=HitZone.None;
        if(hitOverlay!=null)hitOverlay.SetHandCursor(false);
        hoverIn=hoverOut=pressIn=pressOut=0;
        swap=swapTo;
        swapStart=bounceStart=0;
        OutputLift=0;
        StopPose();
        SetPauseLight(!AccessSettings.HighContrast && (ResolveState() is OrbState.Connected or OrbState.Direct),false);
        Pose();
        if(StaticCapture)return;
        SetCompositionOpacity(inBodyPath, .85f);
        SetCompositionOpacity(outBodyPath, .85f);
        SetCompositionOpacity(inGlintPulsePath, 0.0f);
        SetCompositionOpacity(outGlintPulsePath, 0.0f);
        SetCompositionOpacity(ripple,0);
        StopSweep();
        foreach(var item in new UIElement[]{inputFace,outputFace,ripple}){
            var v=ElementCompositionPreview.GetElementVisual(item);
            v.StopAnimation("Scale");
            v.Scale=System.Numerics.Vector3.One;
        }
        hoveredZone=HitZone.None;
    }

    static void SetCompositionOpacity(UIElement? el, float opacity)
    {
        if (el == null) return;
        var v = ElementCompositionPreview.GetElementVisual(el);
        v.StopAnimation("Opacity");
        v.Opacity = opacity;
    }

    static byte CompensateRestingAlpha(byte tableAlpha) =>
        (byte)Math.Min(255, (int)Math.Round(tableAlpha / 0.85));

    // ---- Analytic Circular Hit Testing (Hero Only) ----

    HitZone HitTest(Point pos)
    {
        static double Distance(Point a,Point b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
        double d=Distance(pos,OutputCenter);
        // A press must not shrink the clickable area underneath the pointer.
        double frontRadius=orbR*Math.Max(1+swap*.48,OutputScale);
        if(d<=frontRadius)return HitZone.Output;
        if(swap<.5 && Distance(pos,InputCenter)<=orbR*Math.Max(1,InputScale) && d>=frontRadius+cutR-orbR)
            return HitZone.Input;
        return HitZone.None;
    }

    void Hover(HitZone zone){
        if(pressedZone!=HitZone.None && pressedZone!=zone)pressedZone=HitZone.None;
        if(zone==hoveredZone)return;
        boost.LeaveFace();
        var prev=hoveredZone;
        hoveredZone=zone;
        hitOverlay!.SetHandCursor(zone!=HitZone.None);
        RefreshCursorHint();
        if(prev==HitZone.Input || zone==HitZone.Input)AnimateHoverGlint(inGlintPath,zone==HitZone.Input);
        if(prev==HitZone.Output || zone==HitZone.Output)AnimateHoverGlint(outGlintPath,zone==HitZone.Output);
        StartPose();
    }
    void RefreshCursorHint(){
        if(hitOverlay==null)return;
        ToolTipService.SetToolTip(hitOverlay,BoostFace(hoveredZone) && BoostArmed?BoostHint: hoveredZone switch{
            HitZone.Output when RingLayout=>"左键恢复映射 · 连滚三次后点击确认超频 · 中键暂停或恢复 · 右键切换浮动应用名",
            HitZone.Output=>"左键直连 · 滚轮切换映射 · 中键自动切换 · 右键切换浮动应用名",
            HitZone.Input=>"左键测试震动 · 连滚三次后点击确认超频 · 中键暂停或恢复 · 右键刷新后台应用",
            _=>null
        });
    }
    internal void MoveAt(Point position){
        pointerLocation=position;
        Hover(HitTest(position));
    }
    void OnStagePointerMoved(object sender,PointerRoutedEventArgs e){
        if(captured==null || captured==e.Pointer.PointerId)MoveAt(e.GetCurrentPoint(hitOverlay).Position);
    }
    void OnStagePointerExited(object sender,PointerRoutedEventArgs e){
        if(captured==null || captured==e.Pointer.PointerId){
            pointerLocation=null;
            Hover(HitZone.None);
        }
    }
    void OnPointerLost(object sender,PointerRoutedEventArgs e){
        if(captured!=e.Pointer.PointerId)return;
        CancelPointer();
        pointerLocation=null;
        Hover(HitZone.None);
        StartPose();
    }
    void CancelPointer(){
        captured=null;
        pressedZone=HitZone.None;
    }
    internal bool MiddleAt(Point point){
        CancelBoost();
        switch(HitTest(point)){
            case HitZone.Output when RingLayout:
            case HitZone.Input:PauseClicked?.Invoke();return true;
            case HitZone.Output:AutomationClicked?.Invoke();return true;
            default:return false;
        }
    }
    internal bool RightAt(Point point){
        CancelBoost();
        switch(HitTest(point)){
            case HitZone.Input:RefreshClicked?.Invoke();return true;
            case HitZone.Output:OptionsClicked?.Invoke();return true;
            default:return false;
        }
    }
    void OnStagePointerPressed(object sender,PointerRoutedEventArgs e){
        var pt=e.GetCurrentPoint(hitOverlay);
        if(captured==null && pt.Properties.IsMiddleButtonPressed && MiddleAt(pt.Position)){e.Handled=true;return;}
        if(captured==null && pt.Properties.IsRightButtonPressed && RightAt(pt.Position)){e.Handled=true;return;}
        if(captured!=null || !pt.Properties.IsLeftButtonPressed || !BeginAt(pt.Position))return;
        if(hitOverlay!.CapturePointer(e.Pointer))captured=e.Pointer.PointerId;
        else CancelPointer();
        e.Handled=true;
    }
    void OnStagePointerReleased(object sender,PointerRoutedEventArgs e){
        if(captured!=e.Pointer.PointerId)return;
        var pt=e.GetCurrentPoint(hitOverlay);
        if(pt.Properties.IsLeftButtonPressed)return;
        captured=null;
        hitOverlay!.ReleasePointerCapture(e.Pointer);
        e.Handled=true;
        ReleaseAt(pt.Position);
    }
    internal bool BeginAt(Point point){
        MoveAt(point);
        pressedZone=hoveredZone;
        if(pressedZone==HitZone.None)return false;
        if(BoostArmed && !BoostFace(pressedZone))CancelBoost();
        boostPress=BoostArmed;
        StartPose();
        return true;
    }
    internal bool ReleaseAt(Point point){
        var zone=pressedZone;
        pressedZone=HitZone.None;
        MoveAt(point);
        StartPose();
        if(zone==HitZone.None || zone!=hoveredZone)return false;
        if(boostPress || BoostArmed){
            if(boostPress && BoostArmed && BoostFace(zone))ConfirmBoost();
            return true;
        }
        ClickEffects++;
        if(zone==HitZone.Output)OutputClicked?.Invoke();
        else{
            if(MotionAllowed)PlayInputRipple();
            InputClicked?.Invoke();
        }
        return true;
    }
    internal bool PressAt(Point point)=>BeginAt(point) && ReleaseAt(point);

    internal void Dismiss()=>StopAllMotion();

    internal float GlowVisualOpacity=>ElementCompositionPreview.GetElementVisual(GlowPlane).Opacity;

    internal void SettleForMorph(){
        swapTo=RingLayout?1:0;
        StopAllMotion();
        StopSweep();
    }
    internal bool MorphSettled=>!moving && !renderingRoute && !pauseLightRunning && swapStart==0 && bounceStart==0 &&
        swap==(RingLayout?1:0) && glowMix==1 && OutputLift==0;
    internal object MorphAppearance=>(model,mode,ResolveState(),dark,AccessSettings.HighContrast);
    internal OutputMode MorphMode=>mode;

    internal void ExchangeTo(bool directLayout){
        double target=directLayout?1:0;
        if(swapTo==target)return;
        ResetOverclockMotion();
        swapFrom=swap;
        swapTo=target;
        if(!MotionAllowed){swap=swapTo;swapStart=0;Pose();return;}
        swapStart=Stopwatch.GetTimestamp();
        StartPose();
    }
    void StartPose(){
        if(moving || !MotionAllowed)return;
        lastFrame=Stopwatch.GetTimestamp();
        moving=true;
        CompositionTarget.Rendering+=AnimatePose;
    }
    void StopPose(){
        if(!moving)return;
        CompositionTarget.Rendering-=AnimatePose;
        moving=false;
    }
    void AnimatePose(object? sender,object args){
        if(!MotionAllowed){StopAllMotion();return;}
        long now=Stopwatch.GetTimestamp();
        double dt=Stopwatch.GetElapsedTime(lastFrame,now).TotalMilliseconds;
        lastFrame=now;
        bool pending=false;
        void Smooth(ref double value,bool active,double ms){
            double goal=active?1:0;
            value=goal+(value-goal)*Math.Exp(-dt/ms);
            if(Math.Abs(value-goal)<.004)value=goal;
            else pending=true;
        }
        Smooth(ref hoverIn,hoveredZone==HitZone.Input,48);
        Smooth(ref hoverOut,hoveredZone==HitZone.Output,48);
        Smooth(ref pressIn,pressedZone==HitZone.Input,32);
        Smooth(ref pressOut,pressedZone==HitZone.Output,32);

        if(pulseStart!=0){
            double t=Stopwatch.GetElapsedTime(pulseStart,now).TotalMilliseconds/pulseDuration;
            clockScale=1+PulseOffset(t,pulseFrom,pulseAmplitude);
            if(t>=1)pulseStart=0;else pending=true;
        }
        if(bounceStart!=0){
            double t=Math.Min(1,Stopwatch.GetElapsedTime(bounceStart,now).TotalMilliseconds/275);
            OutputLift=t<.34?bounceFrom+(6-bounceFrom)*(1-Math.Pow(1-t/.34,2)):6*(1-SmoothStep((t-.34)/.66));
            if(t>=1){OutputLift=0;bounceStart=0;}
            pending=true;
        }
        if(swapStart!=0){
            double t=Math.Min(1,Stopwatch.GetElapsedTime(swapStart,now).TotalMilliseconds/435);
            swap=swapFrom+(swapTo-swapFrom)*t*t*(3-2*t);
            if(t>=1){swap=swapTo;swapStart=0;}
        }
        Pose();
        if(pointerLocation is Point pos && hoveredZone!=HitTest(pos)){
            Hover(HitTest(pos));
            pending=true;
        }
        if(!pending && swapStart==0)StopPose();
    }
    readonly FocusLight pauseLight=new();
    bool pauseLightRunning;
    double glowMix=1,power;
    internal double CurrentLight=>outputGlow?.Opacity+previousGlow?.Opacity??0;
    void SetPauseLight(bool lit,bool ease){
        double target=lit?1:0;
        bool instant=!ease || !MotionAllowed;
        if(lit)inputGlow!.Visibility=outputGlow!.Visibility=previousGlow!.Visibility=Visibility.Visible;
        pauseLightRunning=!instant && power!=target;
        pauseLight.Fade(power,target,280,value=>{
            power=value;
            GlowOpacity();
            if(value==target){
                pauseLightRunning=false;
                if(!lit)inputGlow!.Visibility=outputGlow!.Visibility=previousGlow!.Visibility=Visibility.Collapsed;
            }
        },instant);
    }
    void GlowOpacity(){
        inputGlow!.Opacity=power*(1-swap)*Math.Min(1,.52+.29*hoverIn+.16*pressIn);
        double intensity=power*Math.Min(1,.52+.29*hoverOut+.16*pressOut+.06*OutputLift);
        outputGlow!.Opacity=glowMix*intensity;
        previousGlow!.Opacity=(1-glowMix)*intensity;
    }
    void Pose(){
        // Draw the front face over the input, then let its center fade out.
        double join=swap;
        double x=(ox-ix)*.5*join,y=(oy-iy)*.5*join;
        double a=1+hoverIn*.055-pressIn*.145;
        double b=1+swap*.48+hoverOut*.055-pressOut*.145;
        if(clockRing)b*=clockScale;else a*=clockScale;
        inputFace.Opacity=1-SmoothStep(swap*2);
        bool hollow=RingLayout;
        if(!AccessSettings.HighContrast && !waiting && !paused){
            outBodyPath.Data=hollow || swap>0?outDirectGeo:outSolidGeo;
            double alpha=.85+.15*hoverOut;
            if(!StaticCapture)ElementCompositionPreview.GetElementVisual(outBodyPath).Opacity=(float)alpha;
            centerFill!.Opacity=hollow || swap>0?alpha*(1-SmoothStep((swap-.4)/.6)):0;
        }else centerFill!.Opacity=0;
        static void Position(CompositeTransform pose,double x,double y,double scale){
            pose.TranslateX=x;pose.TranslateY=y;
            pose.ScaleX=pose.ScaleY=scale;
        }
        Position(inputPose,x,y,a);
        Position(outputPose,-x,-y-OutputLift,b);
        if(swapStart==0 && settledJoin!=join){
            settledJoin=join;
            LayoutSettled?.Invoke();
        }

        Position((CompositeTransform)inputGlow!.RenderTransform,x,y,a+.14*hoverIn);
        Position((CompositeTransform)outputGlow!.RenderTransform,-x,-y-OutputLift,b+.14*hoverOut);
        Position((CompositeTransform)previousGlow!.RenderTransform,-x,-y-OutputLift,b+.14*hoverOut);
        GlowOpacity();
        inGlyphFillPath!.Opacity=inGlyphStrokePath!.Opacity=1-SmoothStep(3*swap);
        if(inputFace.Opacity==0)return;
        var center=new Point(ix+(ox-ix-2*x)/a,iy+(oy-iy-2*y-OutputLift)/a);
        double radius=(orbR*b+cutR-orbR)/a;
        bool rest=swap==0 && OutputLift==0 && a==1 && b==1;
        PathGeometry Rear(double r)=>OrbGeometry.Crescent(ix,iy,r,center.X,center.Y,radius);
        inBodyPath.Data=waiting?(rest?inWaitingGeo:OrbGeometry.Band(orbR,waitBandW,Rear)):(rest?inCrescentGeo:Rear(orbR));
        inGlintPulsePath!.Data=rest?inGlintPulseGeo:Rear(orbR);
        inContactPath!.Data=rest?inContactGeo:OrbGeometry.Crescent(ix,iy,orbR-.35,center.X,center.Y,radius+.35);
        if(inContactPath.Fill is RadialGradientBrush shade){
            shade.Center=shade.GradientOrigin=center;
            shade.RadiusX=shade.RadiusY=radius+6;
        }
    }
    void PlayInputRipple(){
        double x=InputCenter.X,y=InputCenter.Y;
        var tone=ProtocolTheme.InputColor(model,paused,waiting);
        Ripples++;
        Canvas.SetZIndex(ripple,1);
        ripple.Stroke=new SolidColorBrush(tone);
        Canvas.SetLeft(ripple,x-orbR);
        Canvas.SetTop(ripple,y-orbR);
        var wave=ElementCompositionPreview.GetElementVisual(ripple);
        wave.CenterPoint=new((float)orbR,(float)orbR,0);
        using var expand=wave.Compositor.CreateVector3KeyFrameAnimation();
        expand.InsertKeyFrame(0,new(.9f,.9f,1));
        expand.InsertKeyFrame(.55f,new(1.33f,1.33f,1));
        expand.InsertKeyFrame(1,new(1.49f,1.49f,1));
        using var fade=wave.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,.85f);
        fade.InsertKeyFrame(.45f,.53f);
        fade.InsertKeyFrame(1,0);
        expand.Duration=fade.Duration=TimeSpan.FromMilliseconds(425);
        wave.StartAnimation("Scale",expand);
        wave.StartAnimation("Opacity",fade);
    }

    internal bool WheelHit(Point point)=>HitTest(point)!=HitZone.None;
    internal bool WheelAt(Point point,int delta){
        if(size!=OrbSize.Hero || delta==0)return false;
        MoveAt(point);
        if(hoveredZone==HitZone.None)return false;
        // Do not coalesce the three gesture events into a single rendering frame.
        if(RingLayout!=(swap>=.5))return true;
        if(ClockOnOutput || hoveredZone==HitZone.Input)OverclockScrolled?.Invoke(delta);
        else{CancelBoost();QueueWheel(delta);}
        return true;
    }
    void OnWheelChanged(object sender,PointerRoutedEventArgs e){
        var pointer=e.GetCurrentPoint(hitOverlay);
        var properties=pointer.Properties;
        if(!properties.IsHorizontalMouseWheel && WheelAt(pointer.Position,properties.MouseWheelDelta))e.Handled=true;
    }
    internal void QueueWheel(int delta){
        if(pendingWheel==0)CompositionTarget.Rendering+=FlushWheel;
        pendingWheel+=delta;
        if(pendingWheel==0)CompositionTarget.Rendering-=FlushWheel;
    }
    void FlushWheel(object? sender,object args){
        CompositionTarget.Rendering-=FlushWheel;
        int delta=pendingWheel;
        pendingWheel=0;
        if(IsLoaded && delta!=0)ModeScrolled?.Invoke(delta);
    }
}
