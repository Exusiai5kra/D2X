using System;

namespace D2X;

internal readonly record struct RgbColor(byte A,byte R,byte G,byte B)
{
    internal static RgbColor FromRgb(byte r,byte g,byte b)=>new(255,r,g,b);
    internal static RgbColor Mix(RgbColor a,RgbColor b,double t){
        t=Math.Clamp(t,0,1);
        return new(
            (byte)Math.Round(a.A+(b.A-a.A)*t),
            (byte)Math.Round(a.R+(b.R-a.R)*t),
            (byte)Math.Round(a.G+(b.G-a.G)*t),
            (byte)Math.Round(a.B+(b.B-a.B)*t));
    }
    internal uint ToArgb()=>((uint)A<<24)|((uint)R<<16)|((uint)G<<8)|B;
}

internal enum InputFamily { Generic, DualSense, Edge, DS4, Xbox, Switch }

internal static class ProtocolColors
{
    internal static readonly OutputMode[] OverviewModes=[OutputMode.Direct,OutputMode.XInput,
        OutputMode.DS4,OutputMode.DS5,OutputMode.DSE,OutputMode.Keyboard];

    internal static readonly OutputMode[] OrbScrollModes=[OutputMode.XInput,OutputMode.DS4,
        OutputMode.DS5,OutputMode.DSE,OutputMode.Keyboard];

    internal static OutputMode Scroll(OutputMode current,int steps,bool orb){
        var modes=orb?OrbScrollModes:OverviewModes;
        int i=Array.IndexOf(modes,current);
        return i<0?current:modes[(i+steps%modes.Length+modes.Length)%modes.Length];
    }

    internal static InputFamily Family(string? model){
        bool Has(string name)=>model?.Contains(name,StringComparison.OrdinalIgnoreCase)==true;
        if(IsEdge(model) || Has("DSE"))return InputFamily.Edge;
        if(Has("DualShock 4") || Has("DualShock4") || Has("DS4"))return InputFamily.DS4;
        if(Has("DualSense") || Has("DS5"))return InputFamily.DualSense;
        if(Has("Xbox") || Has("XInput"))return InputFamily.Xbox;
        if(Has("Switch") || Has("Pro Controller") || Has("Joy-Con") || Has("JoyCon"))return InputFamily.Switch;
        return InputFamily.Generic;
    }
    internal static RgbColor InputColor(string? model,bool paused=false,bool waiting=false)=>
        paused || waiting?RgbColor.FromRgb(0x83,0x90,0xA0):Family(model) switch{
            InputFamily.Edge=>Tone(OutputMode.DSE),
            InputFamily.DualSense=>Tone(OutputMode.DS5),
            InputFamily.DS4=>Tone(OutputMode.DS4),
            InputFamily.Xbox=>Tone(OutputMode.XInput),
            InputFamily.Switch=>RgbColor.FromRgb(0xE0,0x3A,0x4A),
            _=>RgbColor.FromRgb(0x7E,0x8A,0x9A)
        };

    internal static string OutputName(OutputMode mode)=>mode switch{
        OutputMode.XInput=>"Xbox 360",OutputMode.DS4=>"DualShock 4",OutputMode.DS5=>"DualSense",
        OutputMode.DSE=>"DualSense Edge",OutputMode.Keyboard=>"键盘",_=>"直连"
    };

    internal static bool IsEdge(string? model)=>
        !string.IsNullOrEmpty(model) && model.Contains("Edge",StringComparison.OrdinalIgnoreCase);

    internal static RgbColor Tone(OutputMode mode,string? model=null)=>mode switch{
        OutputMode.XInput=>RgbColor.FromRgb(0x16,0xAF,0x57),
        OutputMode.DS4=>RgbColor.FromRgb(0xF4,0x7F,0x82),
        OutputMode.DS5=>RgbColor.FromRgb(0x28,0x82,0xED),
        OutputMode.Direct when !string.IsNullOrEmpty(model)=>InputColor(model),
        OutputMode.DSE or OutputMode.Direct=>RgbColor.FromRgb(0x97,0x50,0xED),
        OutputMode.Keyboard=>RgbColor.FromRgb(0xEF,0x92,0x11),
        _=>IsEdge(model)?RgbColor.FromRgb(0x97,0x50,0xED):RgbColor.FromRgb(0x28,0x82,0xED)
    };

    internal static RgbColor Symbol(OutputMode mode,bool dark,string? model=null){
        var tone=Tone(mode,model);
        return dark?RgbColor.Mix(tone,RgbColor.FromRgb(255,255,255),.23):tone;
    }

    internal static RgbColor CapsuleSurface(bool dark)=>dark?RgbColor.FromRgb(48,48,52):RgbColor.FromRgb(255,255,255);
    internal static RgbColor CapsuleBorder(bool dark)=>dark?new(42,255,255,255):new(30,0,0,0);
    internal static RgbColor CapsuleInk(bool dark)=>dark?RgbColor.FromRgb(255,255,255):RgbColor.FromRgb(32,32,34);

    internal static string TrayIconName(Status s,bool paused){
        if(paused)return "Paused";
        if(s.Released)return "Direct";
        if(s.Raw==null || s.NeedsAdmin || s.Mode==OutputMode.Direct)return "Waiting";
        string suffix=s.Mode switch{
            OutputMode.XInput=>"XInput",OutputMode.DS4=>"DS4",OutputMode.DS5=>"DS5",
            OutputMode.DSE=>"DSE",OutputMode.Keyboard=>"Keyboard",_=>""
        };
        return suffix.Length==0?"Waiting":(IsEdge(s.Model)?"DSE-":"DS5-")+suffix;
    }
}
