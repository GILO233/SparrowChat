// Windows x64. All D3D and OpenVR calls run on the same UI thread.
#include <d3d11.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <cstdint>
using Microsoft::WRL::ComPtr;
static ComPtr<ID3D11Device> device;
static ComPtr<ID3D11DeviceContext> context;
static DWORD owner;
static unsigned uploads;
static uint64_t bytesQueued;
#define API extern "C" __declspec(dllexport) HRESULT __cdecl
API BeginDevice(int index) {
    if (device) return E_UNEXPECTED;
    uploads=0;bytesQueued=0;
    ComPtr<IDXGIFactory1> factory;
    ComPtr<IDXGIAdapter1> adapter;
    HRESULT hr=CreateDXGIFactory1(IID_PPV_ARGS(&factory));
    if (FAILED(hr)) return hr;
    hr=factory->EnumAdapters1(index<0?0:index,&adapter);
    if (FAILED(hr)) return hr;
    owner=GetCurrentThreadId();
    return D3D11CreateDevice(adapter.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context);
}
API CreateImage(UINT width,UINT height,ID3D11Texture2D** out) {
    if (!device || GetCurrentThreadId()!=owner || !out) return E_UNEXPECTED;
    D3D11_TEXTURE2D_DESC d{};
    d.Width=width; d.Height=height; d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
    d.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
    d.Usage=D3D11_USAGE_DEFAULT;
    d.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
    return device->CreateTexture2D(&d,nullptr,out);
}
API CreateSharedImage(UINT width,UINT height,ID3D11Texture2D** out,HANDLE* shared) {
    if(!device || GetCurrentThreadId()!=owner || !out || !shared) return E_UNEXPECTED;
    D3D11_TEXTURE2D_DESC d{};
    d.Width=width; d.Height=height; d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
    d.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
    d.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
    d.MiscFlags=D3D11_RESOURCE_MISC_SHARED;
    ComPtr<ID3D11Texture2D> t;
    HRESULT hr=device->CreateTexture2D(&d,nullptr,&t);
    if(FAILED(hr)) return hr;
    ComPtr<IDXGIResource> resource;
    hr=t.As(&resource);
    if(FAILED(hr)) return hr;
    hr=resource->GetSharedHandle(shared);
    if(SUCCEEDED(hr)) *out=t.Detach();
    return hr;
}
API UpdateImage(ID3D11Texture2D* image,const void* pixels,int stride) {
    if (!context || !image || !pixels || GetCurrentThreadId()!=owner) return E_UNEXPECTED;
    D3D11_TEXTURE2D_DESC desc{};
    image->GetDesc(&desc);
    if(stride<int(desc.Width*4))return E_INVALIDARG;
    context->UpdateSubresource(image,0,nullptr,pixels,stride,0);
    // Bound queued data without forcing submission on every layer.
    bytesQueued+=uint64_t(desc.Width)*desc.Height*4;
    if((desc.MiscFlags&D3D11_RESOURCE_MISC_SHARED) || ++uploads>=5 || bytesQueued>=20*1024*1024){
        context->Flush();uploads=0;bytesQueued=0;
    }
    return device->GetDeviceRemovedReason();
}
API ReleaseImage(ID3D11Texture2D* image){
    if(image) image->Release();
    return S_OK;
}
API RecoveryDeviceReason(){return device?device->GetDeviceRemovedReason():E_UNEXPECTED;}
API RecoveryAbandonDevice(){context.Reset();device.Reset();return S_OK;}
API ProcessVideoMemory(UINT64* local,UINT64* remote){
    if(!device || GetCurrentThreadId()!=owner)return E_UNEXPECTED;
    ComPtr<IDXGIDevice> dx;
    ComPtr<IDXGIAdapter> adapter;
    ComPtr<IDXGIAdapter3> info;
    HRESULT hr=device.As(&dx);
    if(FAILED(hr))return hr;
    if(FAILED(hr=dx->GetAdapter(&adapter)))return hr;
    if(FAILED(hr=adapter.As(&info)))return hr;
    DXGI_QUERY_VIDEO_MEMORY_INFO usage{};
    if(FAILED(hr=info->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP_LOCAL,&usage)))return hr;
    *local=usage.CurrentUsage;
    if(FAILED(hr=info->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP_NON_LOCAL,&usage)))return hr;
    *remote=usage.CurrentUsage;
    return S_OK;
}
API EndDevice(){
    if(context)context->Flush();
    context.Reset(); device.Reset();
    return S_OK;
}

#include <DirectXPackedVector.h>
#include <cmath>
API MirrorDevice(ID3D11Device** out){
    if(!device || !out || owner!=GetCurrentThreadId())return E_UNEXPECTED;
    *out=device.Get(); // borrowed, valid during this frame
    return S_OK;
}
static BYTE gamma8(float v){
    if(!(v>0))return 0;
    if(v>=1)return 255;
    return BYTE(255*(v<0.0031308f?12.92f*v:1.055f*powf(v,1/2.4f)-.055f)+.5f);
}
// Keep exactly one immutable CPU-readable snapshot. Never re-read the live mirror when selecting.
API FreezeMirror(ID3D11ShaderResourceView* view,UINT* w,UINT* h,ID3D11Texture2D** snapshot){
    if(!view || !device || !w || !h || !snapshot || owner!=GetCurrentThreadId())return E_INVALIDARG;
    *snapshot=nullptr;
    ComPtr<ID3D11Resource> resource;
    view->GetResource(&resource);
    ComPtr<ID3D11Texture2D> src;
    HRESULT hr=resource.As(&src);
    if(FAILED(hr))return hr;
    D3D11_TEXTURE2D_DESC d{};
    src->GetDesc(&d);
    if(d.SampleDesc.Count!=1 || d.Width>8192 || d.Height>8192)return E_NOTIMPL;
    if(!d.Width || !d.Height || uint64_t(d.Width)*d.Height>36000000)return E_INVALIDARG;
    auto f=d.Format;
    bool rgba=f==DXGI_FORMAT_R8G8B8A8_UNORM || f==DXGI_FORMAT_R8G8B8A8_UNORM_SRGB || f==DXGI_FORMAT_R8G8B8A8_TYPELESS;
    bool fp=f==DXGI_FORMAT_R16G16B16A16_FLOAT || f==DXGI_FORMAT_R16G16B16A16_TYPELESS;
    bool ten=f==DXGI_FORMAT_R10G10B10A2_UNORM || f==DXGI_FORMAT_R10G10B10A2_TYPELESS;
    if(!rgba && !fp && !ten && f!=DXGI_FORMAT_B8G8R8A8_UNORM && f!=DXGI_FORMAT_B8G8R8A8_UNORM_SRGB &&
        f!=DXGI_FORMAT_B8G8R8A8_TYPELESS && f!=DXGI_FORMAT_B8G8R8X8_UNORM)return E_NOTIMPL;
    d.Usage=D3D11_USAGE_STAGING;d.BindFlags=d.MiscFlags=0;
    d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;d.ArraySize=d.MipLevels=1;
    ComPtr<ID3D11Texture2D> staging;
    hr=device->CreateTexture2D(&d,nullptr,&staging);
    if(FAILED(hr))return hr;
    context->CopySubresourceRegion(staging.Get(),0,0,0,0,src.Get(),0,nullptr);
    *w=d.Width;*h=d.Height;*snapshot=staging.Detach();
    return S_OK;
}
API ReadFrozen(ID3D11Texture2D* staging,UINT left,UINT top,UINT width,UINT height,
               UINT outW,UINT outH,BYTE* pixels,int stride){
    if(!staging || !device || owner!=GetCurrentThreadId() || !pixels || !outW || !outH ||
       outW>8192 || outH>8192 || stride<int(outW*4))return E_INVALIDARG;
    D3D11_TEXTURE2D_DESC d{};staging->GetDesc(&d);
    if(!width || !height || width>d.Width || height>d.Height || left>d.Width-width || top>d.Height-height)return E_INVALIDARG;
    auto f=d.Format;
    bool rgba=f==DXGI_FORMAT_R8G8B8A8_UNORM || f==DXGI_FORMAT_R8G8B8A8_UNORM_SRGB || f==DXGI_FORMAT_R8G8B8A8_TYPELESS;
    bool fp=f==DXGI_FORMAT_R16G16B16A16_FLOAT || f==DXGI_FORMAT_R16G16B16A16_TYPELESS;
    bool ten=f==DXGI_FORMAT_R10G10B10A2_UNORM || f==DXGI_FORMAT_R10G10B10A2_TYPELESS;
    D3D11_MAPPED_SUBRESOURCE map{};
    HRESULT hr=context->Map(staging,0,D3D11_MAP_READ,0,&map);
    if(FAILED(hr))return hr;
    auto color=[&](UINT x,UINT y,BYTE* dst){
            auto row=static_cast<const BYTE*>(map.pData)+size_t(map.RowPitch)*y;
            if(ten){
                UINT c=reinterpret_cast<const UINT*>(row)[x];
                dst[0]=BYTE(c>>22);dst[1]=BYTE(c>>12);dst[2]=BYTE(c>>2);
            }else if(fp){
                auto c=reinterpret_cast<const unsigned short*>(row)+x*4;
                for(int k=0;k<3;k++)dst[k]=gamma8(DirectX::PackedVector::XMConvertHalfToFloat(c[2-k]));
            }else{
                auto c=row+x*4;dst[0]=c[rgba?2:0];dst[1]=c[1];dst[2]=c[rgba?0:2];
            }
            dst[3]=255;
    };
    for(UINT y=0;y<outH;y++){
        BYTE* dst=pixels+stride*y;
        if(width==outW && height==outH){
            for(UINT x=0;x<outW;x++,dst+=4)color(left+x,top+y,dst);
            continue;
        }
        // Box filter the preview directly, without a second full-size BGRA bitmap.
        UINT y0=y*height/outH, y1=(y+1)*height/outH;
        if(y1==y0)++y1;
        for(UINT x=0;x<outW;x++,dst+=4){
            UINT x0=x*width/outW,x1=(x+1)*width/outW;
            if(x1==x0)++x1;
            UINT sum[3]={},n=(x1-x0)*(y1-y0);
            for(UINT j=y0;j<y1;j++)for(UINT i=x0;i<x1;i++){
                BYTE p[4];color(left+i,top+j,p);
                for(int k=0;k<3;k++)sum[k]+=p[k];
            }
            for(int k=0;k<3;k++)dst[k]=BYTE((sum[k]+n/2)/n);
            dst[3]=255;
        }
    }
    context->Unmap(staging,0);
    return S_OK;
}

API TestMirrorView(ID3D11Texture2D* image,ID3D11ShaderResourceView** out){
    if(!device || owner!=GetCurrentThreadId() || !image || !out)return E_INVALIDARG;
    return device->CreateShaderResourceView(image,nullptr,out);
}

#include <d2d1.h>
#include <dwrite.h>
#include <vector>
static ComPtr<ID2D1Factory> f2;
static ComPtr<IDWriteFactory> fw;

struct Painter{
 ComPtr<ID2D1RenderTarget> target;
 ComPtr<ID2D1SolidColorBrush> brush;
 ComPtr<ID2D1StrokeStyle> rounded;
};
static D2D1_COLOR_F Color32(UINT c){return D2D1::ColorF(c&0xffffff,(c>>24)/255.f);}
static ID2D1SolidColorBrush* Ink(Painter* p,UINT color){p->brush->SetColor(Color32(color));return p->brush.Get();}
API GpuOpen(ID3D11Texture2D* texture,Painter** out){
 if(!texture || !out || owner!=GetCurrentThreadId())return E_INVALIDARG;
 if(!f2){HRESULT h=D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,f2.GetAddressOf());if(FAILED(h))return h;}
 auto p=new(std::nothrow) Painter();if(!p)return E_OUTOFMEMORY;
 ComPtr<IDXGISurface> surface;
 HRESULT h=texture->QueryInterface(IID_PPV_ARGS(&surface));
 if(SUCCEEDED(h))h=f2->CreateDxgiSurfaceRenderTarget(surface.Get(),D2D1::RenderTargetProperties(
  D2D1_RENDER_TARGET_TYPE_HARDWARE,D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED),96,96),&p->target);
 if(SUCCEEDED(h))h=p->target->CreateSolidColorBrush(D2D1::ColorF(0),&p->brush);
 if(SUCCEEDED(h))h=f2->CreateStrokeStyle(D2D1::StrokeStyleProperties(D2D1_CAP_STYLE_ROUND,D2D1_CAP_STYLE_ROUND,D2D1_CAP_STYLE_ROUND,D2D1_LINE_JOIN_ROUND),nullptr,0,&p->rounded);
 if(FAILED(h)){delete p;return h;}
 *out=p;return S_OK;
}
API GpuClose(Painter* p){delete p;return S_OK;}
API GpuBegin(Painter* p,int clear){
 p->target->BeginDraw();
 p->target->SetTransform(D2D1::Matrix3x2F::Identity());
 p->target->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
 if(clear)p->target->Clear(D2D1::ColorF(0,0));return S_OK;
}
API GpuEnd(Painter* p){return p->target->EndDraw();}
API GpuTransform(Painter* p,const D2D1_MATRIX_3X2_F* m){p->target->SetTransform(m);return S_OK;}
API GpuClip(Painter* p,float l,float t,float r,float b,int push){
 if(push)p->target->PushAxisAlignedClip(D2D1::RectF(l,t,r,b),D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);else p->target->PopAxisAlignedClip();return S_OK;
}
API GpuPrimitive(Painter* p,int kind,float x,float y,float w,float h,UINT color,float width){
 auto b=Ink(p,color);
 auto e=D2D1::Ellipse(D2D1::Point2F(x+w/2,y+h/2),w/2,h/2);
 if(kind==0)p->target->FillEllipse(e,b);
 else if(kind==1)p->target->DrawEllipse(e,b,width,p->rounded.Get());
 else if(kind==2)p->target->FillRectangle(D2D1::RectF(x,y,x+w,y+h),b);
 else p->target->DrawLine(D2D1::Point2F(x,y),D2D1::Point2F(w,h),b,width,p->rounded.Get());
 return S_OK;
}
API GpuPath(Painter* p,const D2D1_POINT_2F* xy,const BYTE* types,int n,int winding,UINT color,float width,int round){
 ComPtr<ID2D1PathGeometry> path; HRESULT hr=f2->CreatePathGeometry(&path);if(FAILED(hr))return hr;
 ComPtr<ID2D1GeometrySink> sink;hr=path->Open(&sink);if(FAILED(hr))return hr;
 sink->SetFillMode(winding?D2D1_FILL_MODE_WINDING:D2D1_FILL_MODE_ALTERNATE);
 bool open=false;
 for(int i=0;i<n;i++){
  int k=types[i]&7;
  if(k==0){if(open)sink->EndFigure(D2D1_FIGURE_END_OPEN);sink->BeginFigure(xy[i],D2D1_FIGURE_BEGIN_FILLED);open=true;}
  else if(open && k==3 && i+2<n){sink->AddBezier(D2D1::BezierSegment(xy[i],xy[i+1],xy[i+2]));i+=2;}
  else if(open)sink->AddLine(xy[i]);
  if(open && (types[i]&128)){sink->EndFigure(D2D1_FIGURE_END_CLOSED);open=false;}
 }
 if(open)sink->EndFigure(D2D1_FIGURE_END_OPEN);
 hr=sink->Close();if(FAILED(hr))return hr;
 if(width>0)p->target->DrawGeometry(path.Get(),Ink(p,color),width,round?p->rounded.Get():nullptr);
 else p->target->FillGeometry(path.Get(),Ink(p,color));
 return S_OK;
}
API GpuText(Painter* p,const wchar_t* txt,int len,const wchar_t* family,float size,float x,float y,float w,float h,UINT color){
 if(!fw){HRESULT hr=DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,__uuidof(IDWriteFactory),reinterpret_cast<IUnknown**>(fw.GetAddressOf()));if(FAILED(hr))return hr;}
 ComPtr<IDWriteTextFormat> style;HRESULT hr=fw->CreateTextFormat(family,nullptr,DWRITE_FONT_WEIGHT_NORMAL,DWRITE_FONT_STYLE_NORMAL,DWRITE_FONT_STRETCH_NORMAL,size,L"zh-CN",&style);
 if(FAILED(hr))return hr;
 style->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);style->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
 style->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
 DWRITE_TRIMMING tr{DWRITE_TRIMMING_GRANULARITY_CHARACTER,0,0};ComPtr<IDWriteInlineObject> ell;
 if(SUCCEEDED(fw->CreateEllipsisTrimmingSign(style.Get(),&ell)))style->SetTrimming(&tr,ell.Get());
 p->target->DrawText(txt,len,style.Get(),D2D1::RectF(x,y,x+w,y+h),Ink(p,color),D2D1_DRAW_TEXT_OPTIONS_CLIP);
 return S_OK;
}
API GpuCrop(ID3D11Texture2D* source,ID3D11Texture2D* dest,UINT x,UINT y,UINT w,UINT h){
 if(!context || !source || !dest || owner!=GetCurrentThreadId())return E_INVALIDARG;
 D3D11_BOX box{x,y,0,x+w,y+h,1};context->CopySubresourceRegion(dest,0,0,0,0,source,0,&box);
 context->Flush();return device->GetDeviceRemovedReason();
}
API GpuSnapshot(Painter* p,ID3D11Texture2D* source,float w,float h){
 ComPtr<IDXGISurface> surf;HRESULT hr=source->QueryInterface(IID_PPV_ARGS(&surf));if(FAILED(hr))return hr;
 ComPtr<ID2D1Bitmap> bitmap;
 auto prop=D2D1::BitmapProperties(D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED),96,96);
 hr=p->target->CreateSharedBitmap(__uuidof(IDXGISurface),surf.Get(),&prop,&bitmap);
 if(SUCCEEDED(hr))p->target->DrawBitmap(bitmap.Get(),D2D1::RectF(0,0,w,h));
 return hr;
}

API GpuRead(ID3D11Texture2D* src,BYTE* dest,int stride){
 if(!device || !context || !src || !dest || owner!=GetCurrentThreadId())return E_INVALIDARG;
 D3D11_TEXTURE2D_DESC d{};src->GetDesc(&d);if(stride<int(d.Width*4))return E_INVALIDARG;
 d.Usage=D3D11_USAGE_STAGING;d.BindFlags=0;d.MiscFlags=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
 ComPtr<ID3D11Texture2D> st;HRESULT hr=device->CreateTexture2D(&d,nullptr,&st);if(FAILED(hr))return hr;
 context->CopyResource(st.Get(),src);
 D3D11_MAPPED_SUBRESOURCE m{};hr=context->Map(st.Get(),0,D3D11_MAP_READ,0,&m);if(FAILED(hr))return hr;
 for(UINT y=0;y<d.Height;y++){
  auto from=(const BYTE*)m.pData+y*m.RowPitch;auto to=dest+y*stride;
  for(UINT x=0;x<d.Width;x++,from+=4,to+=4){
   UINT a=from[3];to[3]=BYTE(a);
   for(int k=0;k<3;k++)to[k]=a?BYTE((std::min)(255u,(UINT(from[k])*255+a/2)/a)):0;
  }
 }
 context->Unmap(st.Get(),0);return S_OK;
}
