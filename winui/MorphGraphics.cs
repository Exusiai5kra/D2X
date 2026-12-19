using System;
using System.Runtime.InteropServices;
using Windows.Graphics.DirectX;
using Windows.Storage.Streams;
using Windows.UI.Composition;
using WinRT;

namespace D2X;

// The D2D device belongs to the system compositor, not WinUI's compositor.
// Keep the device across transitions; each drawing surface is transition-local.
internal sealed class MorphGraphics : IDisposable
{
    [ComImport,Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorInterop {
        [PreserveSig] int CreateCompositionSurfaceForHandle(nint handle,out nint surface);
        [PreserveSig] int CreateCompositionSurfaceForSwapChain(nint swapChain,out nint surface);
        [PreserveSig] int CreateGraphicsDevice(nint device,out nint graphics);
    }
    [ComImport,Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDrawingSurfaceInterop {
        [PreserveSig] int BeginDraw(nint update,ref Guid iid,out nint context,out Offset offset);
        [PreserveSig] int EndDraw();
    }
    [ComImport,Guid("905A0FEF-BC53-11DF-8C49-001E4FC686DA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBufferByteAccess {
        [PreserveSig] int Buffer(out nint bytes);
    }
    [StructLayout(LayoutKind.Sequential)] struct Offset {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Region {public int X,Y,Right,Bottom;}
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter,int driver,nint software,
        int flags,nint levels,int count,int version,out nint device,out int level,nint context);
    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int type,ref Guid id,nint options,out nint factory);
    delegate int CreateDevice(nint factory,nint dxgi,out nint device);
    delegate void GetTarget(nint context,out nint image);
    delegate int CopyFromMemory(nint bitmap,ref Region rect,nint source,int pitch);
    static T Method<T>(nint obj,int slot) where T:Delegate=>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size));
    static void Release(nint ptr){if(ptr!=0)Marshal.Release(ptr);}
    static void Check(int hr)=>Marshal.ThrowExceptionForHR(hr);
    readonly CompositionGraphicsDevice graphics;
    internal MorphGraphics(Compositor compositor){
        nint d3d=0,dxgi=0,factory=0,d2d=0,device=0;
        try{
            // D3D_DRIVER_TYPE_HARDWARE, D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_SDK_VERSION
            Check(D3D11CreateDevice(0,1,0,0x20,0,0,7,out d3d,out _,0));
            Guid dxgiDevice=new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Check(Marshal.QueryInterface(d3d,in dxgiDevice,out dxgi));
            Guid factory1=new("BB12D362-DAEE-4B9A-AA1D-14BA401CFA1F");
            Check(D2D1CreateFactory(1,ref factory1,0,out factory));
            Check(Method<CreateDevice>(factory,17)(factory,dxgi,out d2d)); // ID2D1Factory1
            Check(compositor.As<ICompositorInterop>().CreateGraphicsDevice(d2d,out device));
            graphics=MarshalInspectable<CompositionGraphicsDevice>.FromAbi(device)!;
        }finally{
            Release(device);Release(d2d);Release(factory);Release(dxgi);Release(d3d);
        }
    }
    internal CompositionDrawingSurface Upload(IBuffer data,int width,int height){
        if(width<=0 || height<=0 || data.Length!=checked(width*height*4))
            throw new ArgumentException("过渡纹理尺寸不匹配");
        var surface=graphics.CreateDrawingSurface(new(width,height),DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DirectXAlphaMode.Premultiplied);
        try{
            var native=surface.As<IDrawingSurfaceInterop>();
            Guid dc=new("E8F7FE7A-191C-466D-AD95-975678BDA998");
            Check(native.BeginDraw(0,ref dc,out var context,out var offset));
            nint image=0,bitmap=0;
            try{
                // ID2D1DeviceContext::GetTarget returns the atlas, not a (0,0) sub-bitmap.
                Method<GetTarget>(context,75)(context,out image);
                if(image==0)throw new InvalidOperationException("D2D 无绘制目标");
                Guid bitmapId=new("A2296057-EA42-4099-983B-539FB6505426");
                Check(Marshal.QueryInterface(image,in bitmapId,out bitmap));
                Check(data.As<IBufferByteAccess>().Buffer(out var pixels));
                Region region=new(){X=offset.X,Y=offset.Y,Right=offset.X+width,Bottom=offset.Y+height};
                Check(Method<CopyFromMemory>(bitmap,10)(bitmap,ref region,pixels,width*4)); // ID2D1Bitmap
                GC.KeepAlive(data);
            }finally{
                Release(bitmap);Release(image);Release(context);
                Check(native.EndDraw());
            }
            return surface;
        }catch{surface.Dispose();throw;}
    }
    public void Dispose()=>graphics.Dispose();
}
