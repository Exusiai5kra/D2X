using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace D2X;

// A snapshot contains names and PIDs only. Open a query handle only for a
// matching basename; process identity is still checked against the full path.
internal static class ProcessCatalog
{
    // Windows 11 26100.4770+: the basic list omits thread/timing data.
    // Keep the original managed path for Windows 10 and older Windows 11.
    const int SystemBasicProcessInformation=252;
    const int SizeMismatch=unchecked((int)0xc0000004);
    [StructLayout(LayoutKind.Sequential)]
    struct Entry {
        public int Next;
        public nint Pid,Parent;
        public ulong Sequence;
        public ushort Length,Capacity;
        public nint Name;
    }
    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int kind,nint data,int size,out int used);
    internal delegate bool Visit(int pid,ReadOnlySpan<char> name);
    static bool? Basic(Visit match){
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,26100))return null;
        int stride=Marshal.SizeOf<Entry>();
        for(int size=65536;size<=8388608;size*=2){
            var bytes=System.Buffers.ArrayPool<byte>.Shared.Rent(size);
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try{
                var buffer=pin.AddrOfPinnedObject();
                int status=NtQuerySystemInformation(SystemBasicProcessInformation,buffer,size,out int used);
                if(status==SizeMismatch)continue;
                if(status!=0 || used>size)return null;
                int offset=0;
                while(offset<=used-stride){
                    var p=MemoryMarshal.Read<Entry>(bytes.AsSpan(offset));
                    if(p.Length!=0 && p.Pid>0){
                        long start=p.Name-buffer;
                        if(start<0 || start>used-p.Length || (p.Length&1)!=0)return null;
                        var name=MemoryMarshal.Cast<byte,char>(bytes.AsSpan((int)start,p.Length));
                        if(match((int)p.Pid,name))return true;
                    }
                    if(p.Next==0)return false;
                    if(p.Next<stride || p.Next>used-offset)return null;
                    offset+=p.Next;
                }
                return null;
            }finally{
                pin.Free();
                System.Buffers.ArrayPool<byte>.Shared.Return(bytes,clearArray:true);
            }
        }
        return null;
    }
    internal static bool Any(Visit match){
        if(Basic(match) is bool result)return result;
        // Avoid treating an unavailable snapshot as every game closing.
        var all=Process.GetProcesses();
        try{
            foreach(var p in all){
                try{if(match(p.Id,p.ProcessName+".exe"))return true;}
                catch(Exception e) when(e is InvalidOperationException or Win32Exception){}
            }
            return false;
        }finally{foreach(var p in all)p.Dispose();}
    }
}
