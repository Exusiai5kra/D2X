using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace D2X;

// One physical press produces one down/up pair, even with several sources per key.
sealed class KeyboardOutput : IDisposable
{
    public static readonly Dictionary<int,string> Labels=Names();
    static Dictionary<int,string> Names(){
        var names=new Dictionary<int,string>{{0,"未绑定"},{32,"空格"},{13,"Enter"},{27,"Esc"},{9,"Tab"},{8,"退格"},
            {16,"Shift"},{17,"Ctrl"},{18,"Alt"},{37,"←"},{38,"↑"},{40,"↓"},{39,"→"},
            {36,"Home"},{35,"End"},{33,"PgUp"},{34,"PgDn"},{45,"Ins"},{46,"Del"}};
        for(int k='A';k<='Z';k++)names[k]=((char)k).ToString();
        for(int k='0';k<='9';k++)names[k]=((char)k).ToString();
        for(int i=0;i<12;i++)names[112+i]="F"+(i+1);
        const string punctuation=";=,-./`";
        for(int i=0;i<punctuation.Length;i++)names[186+i]=punctuation[i].ToString();
        names[219]="[";names[220]="\\";names[221]="]";names[222]="'";
        for(int i=0;i<MouseOutput.Keys.Length;i++)names[MouseOutput.Keys[i]]=Profile.MouseNames[i];
        return names;
    }

    readonly Func<int,bool,bool> send;
    internal Action<int,bool>? Accepted;
    readonly HashSet<int> held=new(32),wanted=new(32);
    readonly List<int> release=new(32);
    readonly TouchpadMouse pad=new();
    readonly MouseOutput mouse;
    bool blockedContacts;
    int blocked;
    bool armed;
    public KeyboardOutput(Func<int,bool,bool>? writer=null){
        send=writer??Write;
        mouse=new((key,down)=>{
            if(!send(key,down))return false;
            Accepted?.Invoke(key,down);return true;
        });
    }
    internal static bool PastThreshold(byte value,int dead)=>value>dead*255/100;
    public bool Submit(Frame frame,Profile profile,bool allowed,double dt=.004){
        if(!allowed || profile.Mode!=OutputMode.Keyboard)return Reset();
        int bits=frame.Bits;
        if(!PastThreshold(frame.LT,profile.Trigger))bits&=~(1<<14);
        if(!PastThreshold(frame.RT,profile.Trigger))bits&=~(1<<15);
        if(!armed){blocked=bits;blockedContacts=frame.Contacts>0;armed=true;}
        if(frame.Contacts==0)blockedContacts=false;
        bool zone=(frame.Held(23) && profile.KeyboardKeys[23]!=0) || (frame.Held(24) && profile.KeyboardKeys[24]!=0);
        blocked&=bits;
        if(zone)bits&=~(1<<17);
        byte buttons=0;
        bits&=~blocked;
        wanted.Clear();
        while(bits!=0){
            int i=System.Numerics.BitOperations.TrailingZeroCount((uint)bits);
            bits&=bits-1;
            if(i>=profile.KeyboardKeys.Length)continue;
            int key=profile.KeyboardKeys[i];
            if(key==0)continue;
            int index=MouseOutput.Keys.IndexOf((byte)key);
            if(index>=0)buttons|=(byte)(1<<index);
            else wanted.Add(key);
        }
        if(!ReleaseUnused())return false;
        foreach(int key in wanted){
            if(held.Contains(key))continue;
            if(!send(key,true)){Reset();return false;}
            held.Add(key);Accepted?.Invoke(key,true);
        }
        var touch=blockedContacts?default:pad.Apply(frame,profile,dt,(buttons&1)!=0,
            !zone && profile.KeyboardKeys[17]==0 && (blocked&(1<<17))==0);
        return mouse.Submit(buttons,touch,held.Contains(17));
    }
    bool ReleaseUnused(){
        release.Clear();
        foreach(int key in held)if(!wanted.Contains(key))release.Add(key);
        foreach(int key in release)if(send(key,false)){held.Remove(key);Accepted?.Invoke(key,false);}
        // Avoid IEnumerable-based subset checks on the per-report path.
        foreach(int key in release)if(held.Contains(key))return false;
        return true;
    }
    public bool Reset(){
        armed=false;pad.Reset();
        wanted.Clear();
        return mouse.Reset() & (held.Count==0 || ReleaseUnused());
    }
    public void Dispose(){
        for(int i=0;i<3;i++){
            if(Reset())return;
            if(i<2)System.Threading.Thread.Sleep(2<<i);
        }
        Log.Write("Windows 未接受键盘松开事件，可能因目标窗口权限较高而被 UIPI 阻止");
    }

    // Win64 INPUT contains an aligned union whose largest member is MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    internal struct Input {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(16)] public uint Flags;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,ref Input input,int size);
    [DllImport("user32.dll")] static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyExW(uint key,uint mode,nint layout);
    internal static Input BuildInput(int key,bool down,uint scan){
        // Keep virtual-key semantics; supply the scan byte and E0 prefix separately.
        bool extended=(scan>>8)==0xE0 || key is >=33 and <=40 or 45 or 46;
        return new Input{Type=1,Key=(ushort)key,Scan=(byte)scan,Flags=(down?0u:2u) | (extended?1u:0u)};
    }
    static bool Write(int key,bool down){
        if(key is 1 or 2 or 4 or 5 or 6)return Native.MouseButton(key,down);
        var input=BuildInput(key,down,MapVirtualKeyExW((uint)key,4,GetKeyboardLayout(0)));
        return SendInput(1,ref input,Marshal.SizeOf<Input>())==1;
    }
}
