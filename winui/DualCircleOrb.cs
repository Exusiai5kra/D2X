// Adapted from AkiR1n/ControllerHelper @ 405ac384 (v0.0.6-preview.2).
using System;
using System.Diagnostics;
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

namespace ControllerHelper;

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

    (OutputMode Mode, bool IsEdge, bool Dark)? lastKey;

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
        bool isEdge = ProtocolTheme.IsEdge(model);
        var key = (mode, isEdge, dark);
        if (lastKey == key) return;
        lastKey = key;

        double r = diameter * 0.5;
        var c = new Point(r, r);
        Color baseColor = mode == OutputMode.Direct
            ? ProtocolTheme.InputColor(model, false, false)
            : ProtocolTheme.OutputColor(mode, model, false, false);
        Color hiColor = mode == OutputMode.Direct
            ? ProtocolTheme.InputHiColor(model, false, false)
            : ProtocolTheme.OutputHiColor(mode, model, false, false);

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

internal sealed class DualCircleOrb : Grid
{
    sealed class StageHitOverlay : Grid
    {
        internal StageHitOverlay(double width, double height)
        {
            Width = width;
            Height = height;
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        internal void SetHandCursor(bool hand)
        {
            try
            {
                ProtectedCursor = hand ? InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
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
    PathGeometry? inCrossGeo;
    readonly PathGeometry?[] outGlyphFills = new PathGeometry?[6];
    readonly PathGeometry?[] outGlyphStrokes = new PathGeometry?[6];

    // Persistent 10-layer paint stack (back to front)
    readonly Canvas stage;
    readonly Canvas inputFace=new(), outputFace=new();
    readonly Ellipse ripple=new(){StrokeThickness=2.4,IsHitTestVisible=false};
    internal int ClickEffects {get;private set;}
    internal bool RippleBehindOutput=>Canvas.GetZIndex(ripple)<Canvas.GetZIndex(outputFace);
    XamlPath? terminator;
    PathGeometry? sweepDisc,sweepRing,sweepWaiting;
    RadialGradientBrush? daylight;
    long sweepStart,tintStart;
    double sweepOrigin,sweepPosition,initialOpacity;
    bool renderingRoute,blending;
    Color tintFrom,tintTo;
    readonly SolidColorBrush routeInk=new();
    internal int SweepDirectionX {get;private set;}
    readonly Ellipse? inputGlow,outputGlow,previousGlow;
    readonly CompositeTransform inputPose=new(),outputPose=new();
    long pairStart;
    bool pairMoving;
    internal double Spread {get;private set;}
    internal double PeakSpread {get;private set;}
    internal bool HasGlow=>inputGlow?.Visibility==Visibility.Visible && outputGlow?.Visibility==Visibility.Visible;
    readonly XamlPath inBodyPath;
    readonly XamlPath? inContactPath, inGlintPath, inGlintPulsePath, inCrossPath;
    readonly XamlPath outBodyPath;
    internal Color? OutputAccent=>(outBodyPath.Fill as SolidColorBrush)?.Color;
    readonly XamlPath? outGlintPath, outGlintPulsePath, outGlyphFillPath, outGlyphStrokePath;
    readonly StageHitOverlay? hitOverlay;

    // State
    string model = "";
    OutputMode mode = OutputMode.XInput;
    bool paused;
    bool waiting = true;
    bool direct;
    int battery = -1;
    bool charging;
    bool managed;
    bool dark = true;
    bool stateApplied;

    (bool IsEdge, OutputMode Mode, OrbState State, bool Dark, bool HighContrast, double Scale)? lastPaletteKey;


    HitZone hoveredZone = HitZone.None;
    int pendingWheel;
    long lastPulseTick;

    internal event Action? InputClicked;
    internal event Action? OutputClicked;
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
                canvasW = 174;
                canvasH = 146;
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
            stage.Children.Add(inputGlow);
            stage.Children.Add(previousGlow);
            stage.Children.Add(outputGlow);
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
            inCrossPath = MakeStrokedLayer(size == OrbSize.Hero ? 3.2 : 1.75);
            inputFace.Children.Add(inCrossPath);
        }

        // Layer 6: Output body (filled circle or EvenOdd annulus; NO stroke)
        outBodyPath = MakeFilledLayer();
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
                terminator=MakeFilledLayer();
                terminator.Visibility=Visibility.Collapsed;
                outputFace.Children.Add(terminator);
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
        }

        // Layer 9: Hero analytic pointer hit overlay (Output priority including Direct hole; neutral gap)
        if (size == OrbSize.Hero)
        {
            Canvas.SetZIndex(outputFace,2);
            stage.Children.Add(ripple);
            SetCompositionOpacity(ripple,0);
            hitOverlay = new StageHitOverlay(canvasW, canvasH);
            Canvas.SetZIndex(hitOverlay,4);
            hitOverlay.PointerMoved += OnStagePointerMoved;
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

    static readonly bool StaticCapture = App.Testing && !Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "--orb-motion");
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
        if (size == OrbSize.Hero && !StaticCapture)
            InitHeroGlintOpacities();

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
            // WinUI requires each Path to own its geometry.
            sweepDisc=OrbGeometry.FullCircle(ox,oy,orbR);
            sweepRing=OrbGeometry.Band(orbR,directBandW,r=>OrbGeometry.FullCircle(ox,oy,r));
            sweepWaiting=OrbGeometry.Band(orbR,waitBandW,r=>OrbGeometry.FullCircle(ox,oy,r));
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
            inCrossGeo = OrbGeometry.Cross(ix - shift * ux, iy - shift * uy, arm);
            inCrossPath!.Data = inCrossGeo;

            bool isCore = size == OrbSize.Core;
            for (int i = 0; i < ProtocolTheme.AllModes.Length; i++)
            {
                var m = ProtocolTheme.AllModes[i];
                outGlyphFills[(int)m] = OrbGeometry.OutputGlyphFill(m, outPt, isCore);
                outGlyphStrokes[(int)m] = OrbGeometry.OutputGlyphStroke(m, outPt, isCore);
            }
        }
    }

    internal void Update(Status s, bool paused, bool dark)
    {
        bool isDirect = !paused && s.Released;
        bool isWaiting = !paused && !s.Released && (s.Raw == null || s.Mode == OutputMode.Direct);
        int bat = !paused && !s.Released && s.Raw is Frame f ? f.Battery : -1;
        bool isCharging = !paused && !s.Released && s.Raw is Frame f2 && f2.Charging;
        Update(
            s.Model,
            s.Released ? OutputMode.Direct : s.Mode,
            paused,
            isWaiting,
            isDirect,
            bat,
            isCharging,
            !paused && s.Managed,
            dark);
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
        bool dark = true)
    {
        string nextModel = model ?? "";
        if (stateApplied &&
            this.model == nextModel &&
            this.mode == mode &&
            this.paused == paused &&
            this.waiting == waiting &&
            this.direct == direct &&
            this.battery == battery &&
            this.charging == charging &&
            this.managed == managed &&
            this.dark == dark)
        {
            return;
        }


        stateApplied = true;
        this.model = nextModel;
        this.mode = mode;
        this.paused = paused;
        this.waiting = waiting;
        this.direct = direct;
        this.battery = battery;
        this.charging = charging;
        this.managed = managed;
        this.dark = dark;

        ApplyAll(force: false);

    }

    OrbState ResolveState() =>
        paused ? OrbState.Paused
        : waiting ? OrbState.Waiting
        : direct || mode == OutputMode.Direct ? OrbState.Direct
        : OrbState.Connected;

    void ApplyAll(bool force)
    {
        OrbState state = ResolveState();
        bool isEdge = ProtocolTheme.IsEdge(model);
        bool hc = AccessSettings.HighContrast;
        double scaleKey = size == OrbSize.Mini ? miniBuiltScale : 1.0;

        var palKey = (isEdge, mode, state, dark, hc, scaleKey);
        if (force || lastPaletteKey != palKey)
        {
            lastPaletteKey = palKey;
            ApplyPaletteAndShapes(state, hc);
        }
        // The battery and HidHide can change without a palette change.
        UpdateAccessibilityLabel(state);


    }

    void ApplyPaletteAndShapes(OrbState state, bool hc)
    {
        bool isWaiting=state==OrbState.Waiting;
        bool isDirect=state==OrbState.Direct;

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

            if (inputGlow != null) inputGlow.Visibility = Visibility.Collapsed;
            if (outputGlow != null) outputGlow.Visibility = previousGlow!.Visibility = Visibility.Collapsed;
            if (inContactPath != null) inContactPath.Visibility = Visibility.Collapsed;
            if (inGlintPath != null) inGlintPath.Visibility = Visibility.Collapsed;
            if (outGlintPath != null) outGlintPath.Visibility = Visibility.Collapsed;
            if (inGlintPulsePath != null) inGlintPulsePath.Visibility = Visibility.Collapsed;
            if (outGlintPulsePath != null) outGlintPulsePath.Visibility = Visibility.Collapsed;

            ApplyGlyphs(state, bg);
            return;
        }

        var input=ProtocolTheme.InputColor(model,isPaused,isWaiting);
        var output=ProtocolTheme.OutputColor(mode,model,isPaused,isWaiting);
        inBodyPath.Data=isWaiting?inWaitingGeo:inCrescentGeo;
        outBodyPath.Data=isWaiting?outWaitingGeo:isDirect?outDirectGeo:outSolidGeo;
        inBodyPath.Fill=new SolidColorBrush(input);
        if(size!=OrbSize.Hero)outBodyPath.Fill=new SolidColorBrush(output);
        if(size==OrbSize.Hero){
            bool fade=MotionAllowed && outBodyPath.Fill==routeInk && SweepDirectionX!=0 &&
                !isWaiting && !isPaused && routeInk.Color!=output;
            if(!fade || tintTo!=output){
                tintFrom=routeInk.Color;
                tintTo=output;
                blending=fade;
                tintStart=Stopwatch.GetTimestamp();
                if(!fade)routeInk.Color=output;
            }
            outBodyPath.Fill=routeInk;
            terminator!.Data=isWaiting?sweepWaiting:isDirect?sweepRing:sweepDisc;
            bool lit=state is OrbState.Connected or OrbState.Direct;
            inputGlow!.Visibility=outputGlow!.Visibility=previousGlow!.Visibility=lit?Visibility.Visible:Visibility.Collapsed;
            if(lit){
                inputGlow.Fill=CreateGlow(input,dark);
                // WinUI may cache a radial brush even after its stop colors change.
                // Crossfade two fixed gradients, with no brush allocation per frame.
                outputGlow.Fill=CreateGlow(output,dark);
                previousGlow.Fill=blending?CreateGlow(routeInk.Color,dark):null;
                outputGlow.Opacity=blending?0:1;
                previousGlow.Opacity=blending?1:0;
            }
            inContactPath!.Visibility=state==OrbState.Connected?Visibility.Visible:Visibility.Collapsed;
            inContactPath.Fill=ProtocolTheme.CreateContactShadeBrush(new Point(ox,oy),cutR,dark);
            inGlintPath!.Visibility=outGlintPath!.Visibility=Visibility.Collapsed;
            inGlintPulsePath!.Visibility=outGlintPulsePath!.Visibility=isWaiting?Visibility.Collapsed:Visibility.Visible;
            // A uniform tint keeps the original pulse timing without a specular highlight.
            inGlintPulsePath.Fill=new SolidColorBrush(ProtocolTheme.InputHiColor(model,isPaused,isWaiting));
            outGlintPulsePath.Fill=new SolidColorBrush(ProtocolTheme.OutputHiColor(mode,model,isPaused,isWaiting));
            outGlintPulsePath.Data=isDirect?outDirectPulseGlintGeo:outSolidPulseGlintGeo;
        }
        ApplyGlyphs(state,new SolidColorBrush(Microsoft.UI.Colors.White));
    }

    void ApplyGlyphs(OrbState state, Brush glyphBrush)
    {
        if (size == OrbSize.Mini) return;

        bool showInputCross = state != OrbState.Waiting;
        inCrossPath!.Visibility = showInputCross ? Visibility.Visible : Visibility.Collapsed;
        if (showInputCross) inCrossPath.Stroke = glyphBrush;

        bool showOutputGlyph = (state == OrbState.Connected || state == OrbState.Paused) && mode != OutputMode.Direct;
        var fillGeo = showOutputGlyph ? outGlyphFills[(int)mode] : null;
        var strokeGeo = showOutputGlyph ? outGlyphStrokes[(int)mode] : null;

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

    static RadialGradientBrush CreateGlow(Color tint,bool dark){
        var glow=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
        byte alpha=dark?(byte)74:(byte)46;
        glow.GradientStops.Add(new GradientStop{Offset=0,Color=ProtocolTheme.WithAlpha(tint,alpha)});
        glow.GradientStops.Add(new GradientStop{Offset=.5,Color=ProtocolTheme.WithAlpha(tint,alpha)});
        glow.GradientStops.Add(new GradientStop{Offset=.73,Color=ProtocolTheme.WithAlpha(tint,(byte)(alpha*.38))});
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
            OrbState.Direct => "原生直连",
            _ => ProtocolTheme.OutputFullName(mode)
        };
        string extra = state == OrbState.Connected && battery >= 0 ? $" · 电量 {battery}%" : "";
        if (state == OrbState.Connected && charging) extra += " · 充电中";
        if (state == OrbState.Connected && managed) extra += " · HidHide 已接管";
        AutomationProperties.SetName(this, $"{inName} → {outName}{extra}");
    }

    // ---- Motion: Restrained Glint Pulses & Hover Brightening (Zero Silhouette Shift) ----

    bool MotionAllowed => size == OrbSize.Hero && !StaticCapture && IsLoaded && UiSettings.AnimationsEnabled && !AccessSettings.HighContrast;

    // The lit hemisphere travels with the selection. Keep the actual output
    // geometry and glyph visible across a reconnect or a switch to Direct.
    internal void Sweep(int direction){
        if(!MotionAllowed || direction==0 || terminator==null)return;
        if(daylight==null){
            daylight=new RadialGradientBrush{RadiusX=.90,RadiusY=.90};
            void Stop(double at,byte alpha,byte level)=>daylight.GradientStops.Add(
                new GradientStop{Offset=at,Color=Color.FromArgb(alpha,level,level,level)});
            Stop(0,0,255);Stop(.43,12,255);Stop(.66,42,255);
            Stop(.75,68,255);Stop(.82,0,255);Stop(.91,61,0);Stop(1,91,0);
            terminator.Fill=daylight;
        }
        // On reversal pick up at the current boundary. Repeated detents in
        // the same direction share a pass rather than flashing back to black.
        int next=Math.Sign(direction);
        if(SweepDirectionX==next && terminator.Opacity>.25)return;
        sweepOrigin=SweepDirectionX!=0 && next!=SweepDirectionX?sweepPosition:-1.25*next;
        initialOpacity=SweepDirectionX==0?0:terminator.Opacity;
        SweepDirectionX=next;
        sweepStart=Stopwatch.GetTimestamp();
        terminator.Visibility=Visibility.Visible;
        PaintSweep(0);
        if(!renderingRoute){
            renderingRoute=true;
            CompositionTarget.Rendering+=AnimateSweep;
        }
    }
    void PaintTint(double t){
        double progress=1-(1-t)*(1-t);
        routeInk.Color=ProtocolTheme.Mix(tintFrom,tintTo,progress);
        outputGlow!.Opacity=progress;
        previousGlow!.Opacity=1-progress;
    }
    void AnimateSweep(object? sender,object args){
        if(!MotionAllowed){StopSweep();return;}
        long now=Stopwatch.GetTimestamp();
        if(blending){
            double t=Math.Min(1,Stopwatch.GetElapsedTime(tintStart,now).TotalMilliseconds/210);
            PaintTint(t);
            blending=t<1;
        }
        if(SweepDirectionX!=0){
            double t=Stopwatch.GetElapsedTime(sweepStart,now).TotalMilliseconds/310;
            if(t<1)PaintSweep(t);
            else{
                SweepDirectionX=0;
                terminator!.Visibility=Visibility.Collapsed;
            }
        }
        if(!blending && SweepDirectionX==0)StopSweep();
    }
    void PaintSweep(double t){
        double travel=t*(1+t*(1- t));
        sweepPosition=sweepOrigin+(1.25*SweepDirectionX-sweepOrigin)*travel;
        // Radius is .90 of the diameter. Keep the bright rim on the leading side.
        var center=new Point(.5+.5*sweepPosition-.74*SweepDirectionX,.5);
        daylight!.Center=daylight.GradientOrigin=center;
        double fade=Math.Min(1,t*4);
        terminator!.Opacity=(initialOpacity+(1-initialOpacity)*fade)*Math.Min(1,(1-t)*3.4);
    }
    void StopSweep(){
        if(!renderingRoute)return;
        CompositionTarget.Rendering-=AnimateSweep;
        renderingRoute=false;
        if(blending)PaintTint(1);
        blending=false;
        SweepDirectionX=0;
        terminator!.Visibility=Visibility.Collapsed;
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

        var a = v.Compositor.CreateScalarKeyFrameAnimation();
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
        var v = ElementCompositionPreview.GetElementVisual(glint==inGlintPath?inBodyPath:outBodyPath);
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1.0f, active ? 1.0f : .85f);
        a.Duration = TimeSpan.FromMilliseconds(100);
        v.StartAnimation("Opacity", a);
    }

    void StopAllMotion()
    {
        if(pendingWheel!=0){CompositionTarget.Rendering-=FlushWheel;pendingWheel=0;}
        if (size != OrbSize.Hero || StaticCapture) return;
        SetCompositionOpacity(inBodyPath, .85f);
        SetCompositionOpacity(outBodyPath, .85f);
        SetCompositionOpacity(inGlintPulsePath, 0.0f);
        SetCompositionOpacity(outGlintPulsePath, 0.0f);
        SetCompositionOpacity(ripple,0);
        EndPair();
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
        double odx = pos.X - ox, ody = pos.Y - oy;
        if (odx * odx + ody * ody <= orbR * orbR)
            return HitZone.Output;

        double idx = pos.X - ix, idy = pos.Y - iy;
        if (idx * idx + idy * idy <= orbR * orbR && odx * odx + ody * ody >= cutR * cutR)
            return HitZone.Input;

        return HitZone.None;
    }

    void OnStagePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        var zone = HitTest(e.GetCurrentPoint(hitOverlay).Position);
        if (zone == hoveredZone) return;

        var prev = hoveredZone;
        hoveredZone = zone;
        hitOverlay.SetHandCursor(zone != HitZone.None);

        ToolTipService.SetToolTip(hitOverlay, zone switch
        {
            HitZone.Output => "点击切换直连与上次输出 · 滚轮切换生效方案的输出",
            HitZone.Input => "点击测试震动 · USB 直连时测试四声道触觉",
            _ => null
        });

        if (prev == HitZone.Input) AnimateHoverGlint(inGlintPath, false);
        else if (prev == HitZone.Output) AnimateHoverGlint(outGlintPath, false);

        if (zone == HitZone.Input) AnimateHoverGlint(inGlintPath, true);
        else if (zone == HitZone.Output) AnimateHoverGlint(outGlintPath, true);
    }

    void OnStagePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        if (hoveredZone == HitZone.Input) AnimateHoverGlint(inGlintPath, false);
        else if (hoveredZone == HitZone.Output) AnimateHoverGlint(outGlintPath, false);
        hoveredZone = HitZone.None;
        hitOverlay.SetHandCursor(false);
    }

    void OnStagePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        var pt = e.GetCurrentPoint(hitOverlay);
        if (!pt.Properties.IsLeftButtonPressed) return;

        e.Handled=PressAt(pt.Position);
    }

    internal bool PressAt(Point point)
    {
        var zone=HitTest(point);
        if(zone==HitZone.None)return false;
        bool front=zone==HitZone.Output;
        if(MotionAllowed)PlayClick(front);
        if(front)OutputClicked?.Invoke();
        else InputClicked?.Invoke();
        return true;
    }

    void AnimatePair(object? sender,object args){
        double t=(Environment.TickCount64-pairStart)/500d;
        if(t>=1 || !MotionAllowed){EndPair();return;}
        static double Ease(double u)=>u*u*(3-2*u);
        double d=t switch{
            <.15 => -2.3*Ease(t/.15),
            <.43 => -2.3+10.8*Ease((t-.15)/.28),
            <.66 => 8.5-10*Ease((t-.43)/.23),
            <.84 => -1.5+2.15*Ease((t-.66)/.18),
            _ => .65*(1-Ease((t-.84)/.16))
        };
        PairPose(d);
    }

    void EndPair(){
        if(!pairMoving)return;
        pairMoving=false;
        CompositionTarget.Rendering-=AnimatePair;
        PairPose(0);
    }

    void PairPose(double distance){
        Spread=distance;
        PeakSpread=Math.Max(PeakSpread,distance);
        double a=1-distance*.012, b=1+distance*.014;
        static void Position(CompositeTransform pose,double shift,double scale){
            pose.TranslateX=pose.TranslateY=shift;
            pose.ScaleX=pose.ScaleY=scale;
        }
        Position(inputPose,-distance,a);
        Position(outputPose,distance,b);
        Position((CompositeTransform)inputGlow!.RenderTransform,-distance,a);
        Position((CompositeTransform)outputGlow!.RenderTransform,distance,b);
        Position((CompositeTransform)previousGlow!.RenderTransform,distance,b);

        // Recompute the overlap in the rear disc's local coordinates. The
        // exposed crescent closes into a full disc when the fronts separate.
        var center=new Point(ix+(ox-ix+2*distance)/a,iy+(oy-iy+2*distance)/a);
        double radius=(orbR*b+cutR-orbR)/a;
        bool rest=distance==0;
        var shape=rest?inCrescentGeo:OrbGeometry.Crescent(ix,iy,orbR,center.X,center.Y,radius);
        inBodyPath.Data=waiting?inWaitingGeo:shape;
        inGlintPulsePath!.Data=rest?inGlintPulseGeo:OrbGeometry.Crescent(ix,iy,orbR,center.X,center.Y,radius);
        inContactPath!.Data=rest?inContactGeo:OrbGeometry.Crescent(ix,iy,orbR-.35,center.X,center.Y,radius+.35);
        if(inContactPath.Fill is RadialGradientBrush shade){
            shade.Center=shade.GradientOrigin=center;
            shade.RadiusX=shade.RadiusY=radius+6;
        }
    }

    void PlayClick(bool front)
    {
        float x=(float)(front?ox:ix), y=(float)(front?oy:iy);
        if(front){
            EndPair();
            PeakSpread=0;
            pairStart=Environment.TickCount64;
            pairMoving=true;
            CompositionTarget.Rendering+=AnimatePair;
        }else{
            var face=ElementCompositionPreview.GetElementVisual(inputFace);
            face.CenterPoint=new(x,y,0);
            var spring=face.Compositor.CreateVector3KeyFrameAnimation();
            spring.InsertKeyFrame(0,new(1,1,1));
            spring.InsertKeyFrame(.17f,new(.84f,.84f,1));
            spring.InsertKeyFrame(.46f,new(1.075f,1.075f,1));
            spring.InsertKeyFrame(.70f,new(.972f,.972f,1));
            spring.InsertKeyFrame(1,new(1,1,1));
            spring.Duration=TimeSpan.FromMilliseconds(335);
            face.StartAnimation("Scale",spring);
        }

        var tone=front?ProtocolTheme.OutputColor(mode,model,paused,waiting)
                      :ProtocolTheme.InputColor(model,paused,waiting);
        Canvas.SetZIndex(ripple,front?3:1);
        ripple.Stroke=new SolidColorBrush(tone);
        Canvas.SetLeft(ripple,x-orbR);
        Canvas.SetTop(ripple,y-orbR);
        var wave=ElementCompositionPreview.GetElementVisual(ripple);
        wave.CenterPoint=new((float)orbR,(float)orbR,0);
        var expand=wave.Compositor.CreateVector3KeyFrameAnimation();
        expand.InsertKeyFrame(0,new(.9f,.9f,1));
        expand.InsertKeyFrame(.55f,new(1.33f,1.33f,1));
        expand.InsertKeyFrame(1,new(1.49f,1.49f,1));
        var fade=wave.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,.85f);
        fade.InsertKeyFrame(.45f,.53f);
        fade.InsertKeyFrame(1,0);
        expand.Duration=fade.Duration=TimeSpan.FromMilliseconds(425);
        wave.StartAnimation("Scale",expand);
        wave.StartAnimation("Opacity",fade);
        ClickEffects++;
    }

    void OnWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (size != OrbSize.Hero) return;
        var properties=e.GetCurrentPoint(this).Properties;
        if(properties.IsHorizontalMouseWheel || properties.MouseWheelDelta==0)return;
        e.Handled=true;
        QueueWheel(properties.MouseWheelDelta);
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
