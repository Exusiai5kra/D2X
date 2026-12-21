using System;
using System.Linq;

namespace D2X;

internal static class BranchMath
{
    internal static BranchPosition NormalizeOffer(double x,double y,double centerX,double height)=>
        new(x>centerX,Math.Clamp(Math.Abs(x-centerX)/centerX,0,1),Math.Clamp(y/height,0,1));

    // One shared grid, only as many rows as the taller column needs.
    // The short column can slide as a block, but never skip a middle row.
    internal static int[] NearestBranchSlots(double[] targets,double[] slots){
        double best=double.MaxValue;
        int offset=0;
        for(int first=0;first<=slots.Length-targets.Length;first++){
            double cost=0;
            for(int i=0;i<targets.Length;i++){
                double delta=targets[i]-slots[first+i];
                cost+=delta*delta;
            }
            if(cost<best){best=cost;offset=first;}
        }
        return Enumerable.Range(offset,targets.Length).ToArray();
    }
}

internal static class BranchLight
{
    internal const double TravelMs=280,TotalMs=640,DipLevel=.75,PeakFlash=.35;
    static double Cosine(double x)=>.5-.5*Math.Cos(Math.PI*Math.Clamp(x,0,1));
    // Phase 1 (0..280ms): slow -> fast -> gently slower (cubic Hermite: v0=0.12, vPeak=1.335, v1=0.60),
    // sweeping color + glow from center Tip to outer label while leaving the unreached outer leg gray.
    // Phase 2 (280..640ms): two gentle brightness dips (100% -> 75% -> 100% -> 75% -> 100%), never dimming to gray.
    internal static (double advance,double lit,double flash,double textMix) At(double ms){
        if(ms<TravelMs){
            double t=Math.Clamp(ms/TravelMs,0,1);
            double advance=t*(.12+t*(2.16-1.28*t));
            double flash=Math.Min(1,t*5)*(.55+.45*advance);
            double textMix=Math.Clamp((advance-.78)/.22,0,1);
            return (advance,1,flash,textMix);
        }
        if(ms<345){
            double u=Cosine((ms-280)/65.0);
            return (1,1-(1-DipLevel)*u,.55*(1-u),1);
        }
        if(ms<420){
            double u=Cosine((ms-345)/75.0);
            return (1,DipLevel+(1-DipLevel)*u,PeakFlash*u,1);
        }
        if(ms<500){
            double u=Cosine((ms-420)/80.0);
            return (1,1-(1-DipLevel)*u,PeakFlash*(1-u),1);
        }
        if(ms<580){
            double u=Cosine((ms-500)/80.0);
            return (1,DipLevel+(1-DipLevel)*u,PeakFlash*u,1);
        }
        double settle=Cosine((ms-580)/60.0);
        return (1,1,PeakFlash*(1-settle),1);
    }
}
