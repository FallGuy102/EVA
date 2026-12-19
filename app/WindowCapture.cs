using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinRT;

namespace Luma;

// Capture one HWND through Windows Graphics Capture. Never substitute a desktop crop.
static class WindowCapture {
    [DllImport("combase.dll",CharSet=CharSet.Unicode)]
    static extern int WindowsCreateString(string text,int length,out nint value);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint value);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint name,ref Guid iid,out nint factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateItem(nint self,nint window,ref Guid iid,out nint item);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter,int type,nint software,uint flags,nint levels,
        uint count,uint sdk,out nint device,out uint featureLevel,nint context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);
    static void Check(int hr)=>Marshal.ThrowExceptionForHR(hr);
    static GraphicsCaptureItem Target(nint hwnd){
        const string cls="Windows.Graphics.Capture.GraphicsCaptureItem";
        Guid factoryId=new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),itemId=new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint factory=0,item=0;
        Check(WindowsCreateString(cls,cls.Length,out var name));
        try{
            Check(RoGetActivationFactory(name,ref factoryId,out factory));
            var create=Marshal.GetDelegateForFunctionPointer<CreateItem>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory),3*IntPtr.Size));
            Check(create(factory,hwnd,ref itemId,out item));
            return MarshalInterface<GraphicsCaptureItem>.FromAbi(item);
        }finally{
            if(item!=0)Marshal.Release(item);
            if(factory!=0)Marshal.Release(factory);
            WindowsDeleteString(name);
        }
    }
    static IDirect3DDevice GraphicsDevice(){
        Guid dxgiId=new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        nint native=0,dxgi=0,device=0;
        try{
            int hr=D3D11CreateDevice(0,1,0,0x20,0,0,7,out native,out _,0);
            if(hr<0)Check(D3D11CreateDevice(0,5,0,0x20,0,0,7,out native,out _,0));
            Check(Marshal.QueryInterface(native,in dxgiId,out dxgi));
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out device));
            return MarshalInterface<IDirect3DDevice>.FromAbi(device);
        }finally{
            if(device!=0)Marshal.Release(device);
            if(dxgi!=0)Marshal.Release(dxgi);
            if(native!=0)Marshal.Release(native);
        }
    }
    internal static async Task<BitmapSource> Read(nint hwnd,CancellationToken ct){
        if(!GraphicsCaptureSession.IsSupported())throw new InvalidOperationException("系统未启用窗口捕获");
        var target=Target(hwnd);var size=target.Size;
        if(size.Width<2||size.Height<2||(long)size.Width*size.Height>48_000_000)
            throw new InvalidOperationException("窗口尺寸不可用，请还原后再试");
        using var device=GraphicsDevice();
        using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,2,size);
        using var session=pool.CreateCaptureSession(target);
        session.IsCursorCaptureEnabled=false;
        ct.ThrowIfCancellationRequested();session.StartCapture();
        for(int i=0;i<100;i++){
            await Task.Delay(24,ct).ConfigureAwait(false);
            using var frame=pool.TryGetNextFrame();
            if(frame==null)continue;
            if(frame.ContentSize.Width!=size.Width||frame.ContentSize.Height!=size.Height)
                throw new InvalidOperationException("窗口大小已变化，请再截一次");
            using var image=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface,BitmapAlphaMode.Premultiplied).AsTask(ct).ConfigureAwait(false);
            int stride=checked(size.Width*4);
            var pixelData=new byte[checked(stride*size.Height)];
            var buffer=new Windows.Storage.Streams.Buffer((uint)pixelData.Length);
            image.CopyToBuffer(buffer);
            using var reader=DataReader.FromBuffer(buffer);
            reader.ReadBytes(pixelData);
            if(!pixelData.Any(x=>x!=0))throw new InvalidOperationException("这个窗口未返回可用图像");
            var bmp=BitmapSource.Create(size.Width,size.Height,96,96,PixelFormats.Pbgra32,null,pixelData,stride);
            bmp.Freeze();return bmp;
        }
        throw new TimeoutException("没有收到窗口画面，请还原窗口后再试");
    }
}
