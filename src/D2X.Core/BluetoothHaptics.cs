using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace D2X;

// One producer/consumer on the WASAPI MTA. Keep fractional phase across callbacks,
// including 44.1 kHz. Drop stale blocks rather than replaying a delayed impact.
internal sealed class BluetoothHapticResampler
{
    internal const int Rate=3000,Frames=32,Bytes=Frames*2;
    const int Slots=4;
    readonly byte[] blocks=new byte[Slots*Bytes];
    readonly int sourceRate;
    readonly float alpha;
    float left,right,energy;
    int phase,used,head,tail,count;

    internal BluetoothHapticResampler(int sampleRate){
        if(sampleRate<Rate)throw new ArgumentOutOfRangeException(nameof(sampleRate));
        sourceRate=sampleRate;
        alpha=1-MathF.Exp(-2*MathF.PI*1200/sampleRate);
    }
    internal void Reset(){
        phase=used=head=tail=count=0;
        left=right=energy=0;
    }
    static byte Encode(float x)=>unchecked((byte)(sbyte)MathF.Round(Math.Clamp(x*127,-128,127)));
    internal void Feed(ReadOnlySpan<float> stereo,int level){
        float gain=Math.Clamp(level,0,100)*.01f;
        for(int i=0;i+1<stereo.Length;i+=2){
            float l=stereo[i],r=stereo[i+1];
            left+=alpha*((float.IsFinite(l)?l:0)-left);
            right+=alpha*((float.IsFinite(r)?r:0)-right);
            phase+=Rate;
            if(phase<sourceRate)continue;
            phase-=sourceRate;
            if(count==Slots){head=(head+1)%Slots;count--;}
            l=left*gain;r=right*gain;
            energy+=l*l+r*r;
            blocks[tail*Bytes+used++]=Encode(l);
            blocks[tail*Bytes+used++]=Encode(r);
            if(used==Bytes){
                // Compare mean square at the scaled output, before quantisation.
                if(energy>=Bytes*.004f*.004f){tail=(tail+1)%Slots;count++;}
                energy=0;used=0;
            }
        }
    }
    internal bool Pending=>count!=0;
    internal bool Take(Span<byte> pcm){
        if(count==0)return false;
        blocks.AsSpan(head*Bytes,Bytes).CopyTo(pcm);
        head=(head+1)%Slots;count--;
        return true;
    }
}

internal static class BluetoothHaptics
{
    // DualSense Audio-over-HID: sized packets 0x11 and 0x12, independent
    // modulo-16 HID sequence and modulo-256 audio queue counter.
    internal static void Pack(Span<byte> packet,int seq,int counter,ReadOnlySpan<byte> pcm){
        if(packet.Length!=142 || pcm.Length!=64)throw new ArgumentException("HD haptic report size");
        packet[0]=0x32;packet[1]=(byte)((seq&15)<<4);
        packet[2]=0x91;packet[3]=7;packet[4]=0xfe;
        packet.Slice(5,4).Clear();packet[9]=0xff;packet[10]=unchecked((byte)counter);
        packet[11]=0x92;packet[12]=64;
        pcm.CopyTo(packet[13..]);
        packet[77..138].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(packet[138..],Reports.Crc(0xa2,packet[..138]));
    }

    // Capture the default *render* mix, not the microphone. WASAPI and the
    // longer HID writes never run on the controller read thread.
    internal static void Capture(BluetoothNativePs session,ManualResetEvent stop){
        using var enumerator=new MMDeviceEnumerator();
        using var device=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        using var ready=new AutoResetEvent(false);
        using var client=device.AudioClient;
        int rate=client.MixFormat.SampleRate;
        var dsp=new BluetoothHapticResampler(rate);
        client.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.Loopback |
            AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,
            200000,0,WaveFormat.CreateIeeeFloatWaveFormat(rate,2),Guid.Empty);
        client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
        var reader=client.AudioCaptureClient;
        var scratch=new float[checked(client.BufferSize*2)];
        WaitHandle[] waits=[stop,ready];
        Span<byte> pcm=stackalloc byte[64];
        long due=0,lastData=0;
        if(stop.WaitOne(0))return;
        client.Start();
        try{
            session.Ready();
            while(!stop.WaitOne(0)){
                long now=Stopwatch.GetTimestamp();
                if(dsp.Pending && now>=due && dsp.Take(pcm)){
                    session.Send(pcm);
                    // Keep the fractional cadence; don't catch up in a burst after stalls.
                    long interval=Stopwatch.Frequency*32/3000;
                    due=Math.Max(due,now-interval/4)+interval;
                    continue;
                }
                int wait=dsp.Pending?(int)Math.Ceiling((due-now)*1000d/Stopwatch.Frequency):Timeout.Infinite;
                int signal=WaitHandle.WaitAny(waits,wait);
                if(signal==0)return;
                if(signal!=1)continue;
                while(!stop.WaitOne(0) && reader.GetNextPacketSize()>0){
                    nint data=reader.GetBuffer(out int frames,out var flags);
                    try{
                        if(frames==0)break;
                        long stamp=Environment.TickCount64;
                        if((flags&AudioClientBufferFlags.DataDiscontinuity)!=0 || stamp-lastData>60)dsp.Reset();
                        lastData=stamp;
                        if((flags&AudioClientBufferFlags.Silent)!=0 || session.Level==0){
                            dsp.Reset();continue;
                        }
                        int samples=checked(frames*2);
                        if(samples>scratch.Length)throw new InvalidOperationException("WASAPI packet too long");
                        Marshal.Copy(data,scratch,0,samples);
                        dsp.Feed(scratch.AsSpan(0,samples),session.Level);
                    }finally{reader.ReleaseBuffer(frames);}
                }
            }
        }finally{client.Stop();}
    }
}
