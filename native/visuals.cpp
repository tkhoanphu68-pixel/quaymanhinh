#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0A00
#endif
#include <windows.h>
#include <d3d11.h>
#include <d2d1_1.h>
#include <d2d1effects.h>
#include <dwrite.h>
#include <dcomp.h>
#include <wrl/client.h>
#include <cmath>
#include <memory>
#include <algorithm>
using Microsoft::WRL::ComPtr;
#define API extern "C" __declspec(dllexport)
static void check(HRESULT hr){if(FAILED(hr))throw hr;}
struct Device{
    ComPtr<ID3D11Device> gpu;
    ComPtr<IDCompositionDevice> compositor;
    ComPtr<ID2D1Device> draw;
    ComPtr<IDWriteFactory> fonts;
    Device(){
        check(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,&gpu,nullptr,nullptr));
        ComPtr<IDXGIDevice> dx;check(gpu.As(&dx));
        check(DCompositionCreateDevice(dx.Get(),IID_PPV_ARGS(&compositor)));
        ComPtr<ID2D1Factory1> factory;
        check(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,factory.GetAddressOf()));
        check(factory->CreateDevice(dx.Get(),&draw));
        check(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,__uuidof(IDWriteFactory),reinterpret_cast<IUnknown**>(fonts.GetAddressOf())));
    }
};
static std::shared_ptr<Device> cached;
struct Layer {
    int w,h;
    std::shared_ptr<Device> dev;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> root;
    ComPtr<ID2D1DeviceContext> dc;
    ComPtr<IDCompositionSurface> surface;
    ComPtr<ID2D1Bitmap> pixels;
    ComPtr<ID2D1Effect> blur;
    ComPtr<ID2D1LinearGradientBrush> edge;
    IDCompositionDevice* comp(){return dev->compositor.Get();}
    Layer(HWND window,int width,int height):w(width),h(height){
        if(!cached||FAILED(cached->gpu->GetDeviceRemovedReason()))cached=std::make_shared<Device>();
        dev=cached;
        check(comp()->CreateTargetForHwnd(window,TRUE,&target));
        check(comp()->CreateVisual(&root)); check(target->SetRoot(root.Get()));
        check(dev->draw->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE,&dc));
    }
    ~Layer(){if(target){target->SetRoot(nullptr);comp()->Commit();}}
    void newSurface(IDCompositionVisual* visual){
        surface.Reset();
        check(comp()->CreateSurface(w,h,DXGI_FORMAT_B8G8R8A8_UNORM,DXGI_ALPHA_MODE_PREMULTIPLIED,&surface));
        check(visual->SetContent(surface.Get()));
    }
    static D2D1_PIXEL_FORMAT format(){return D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED);}
    void upload(const void* data){
        pixels.Reset();check(dc->CreateBitmap(D2D1::SizeU(w,h),data,4*w,D2D1::BitmapProperties(format()),&pixels));
    }
    template<class Fn>void paint(Fn draw){
        ComPtr<IDXGISurface> dx;POINT offset{};
        check(surface->BeginDraw(nullptr,IID_PPV_ARGS(&dx),&offset));
        try{
            ComPtr<ID2D1Bitmap1> targetBitmap;
            auto props=D2D1::BitmapProperties1(D2D1_BITMAP_OPTIONS_TARGET|D2D1_BITMAP_OPTIONS_CANNOT_DRAW,format());
            check(dc->CreateBitmapFromDxgiSurface(dx.Get(),&props,&targetBitmap));
            dc->SetTarget(targetBitmap.Get());
            dc->BeginDraw();
            dc->SetTransform(D2D1::Matrix3x2F::Translation((float)offset.x,(float)offset.y));
            dc->PushAxisAlignedClip(D2D1::RectF(0,0,(float)w,(float)h),D2D1_ANTIALIAS_MODE_ALIASED);
            dc->Clear(D2D1::ColorF(0,0.f));
            draw();
            dc->PopAxisAlignedClip();
            check(dc->EndDraw());dc->SetTarget(nullptr);
        }catch(...){surface->EndDraw();throw;}
        check(surface->EndDraw());
    }
    ComPtr<IDCompositionAnimation> curve(int mode,double duration){
        ComPtr<IDCompositionAnimation> a;check(comp()->CreateAnimation(&a));
        auto value=[mode](double x){
            double u=std::cbrt(x),f=u*u*(3-2*u);
            return (float)(mode==0?.946+.054*f:mode==1?f:(1-x)*(1-x));
        };
        for(int i=0;i<40;i++){
            float v=value(i/40.);
            check(a->AddCubic(duration*i/40.,v,(float)((value((i+1)/40.)-v)*40/duration),0,0));
        }
        check(a->End(duration,value(1)));return a;
    }
    void page(const void* data,bool incoming){
        ComPtr<IDCompositionVisual> visual;check(comp()->CreateVisual(&visual));
        newSurface(visual.Get());upload(data);
        paint([&]{dc->DrawBitmap(pixels.Get());});
        pixels.Reset();
        ComPtr<IDCompositionEffectGroup> group;check(comp()->CreateEffectGroup(&group));
        auto opacity=curve(incoming?1:2,incoming?.1:.07);
        check(group->SetOpacity(opacity.Get()));check(visual->SetEffect(group.Get()));
        if(incoming){
            ComPtr<IDCompositionScaleTransform> t;check(comp()->CreateScaleTransform(&t));
            auto scale=curve(0,.2);check(t->SetCenterX(w*.5f));check(t->SetCenterY(h*.46f));
            check(t->SetScaleX(scale.Get()));check(t->SetScaleY(scale.Get()));check(visual->SetTransform(t.Get()));
        }
        check(root->AddVisual(visual.Get(),TRUE,nullptr));
    }
    void banner(const void* data){
        newSurface(root.Get());upload(data);
        check(dc->CreateEffect(CLSID_D2D1GaussianBlur,&blur));
        blur->SetInput(0,pixels.Get());
        D2D1_GRADIENT_STOP stops[]={{0,{1,1,1,0}},{.19f,{1,1,1,1}},{.73f,{1,1,1,1}},{1,{1,1,1,0}}};
        ComPtr<ID2D1GradientStopCollection> colors;
        check(dc->CreateGradientStopCollection(stops,4,&colors));
        check(dc->CreateLinearGradientBrush(D2D1::LinearGradientBrushProperties({0,0},{0,(float)h}),colors.Get(),&edge));
    }
    void step(float amount,float visible){
        check(blur->SetValue(D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION,32.f*(1-amount)));
        edge->SetEndPoint({0,visible});
        paint([&]{
            auto p=D2D1::LayerParameters();
            p.contentBounds=D2D1::RectF(0,0,(float)w,visible);
            p.opacity=amount;p.opacityBrush=edge.Get();
            dc->PushLayer(p,nullptr);
            auto offset=D2D1::Point2F(0,visible-h);
            auto area=D2D1::RectF(0,0,(float)w,(float)h);
            dc->DrawImage(blur.Get(),&offset,&area);
            dc->PopLayer();
        });
        check(comp()->Commit());
    }
    void brand(){
        newSurface(root.Get());
        ComPtr<IDWriteTextFormat> font;
        check(dev->fonts->CreateTextFormat(L"Segoe UI",nullptr,DWRITE_FONT_WEIGHT_LIGHT,DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH_NORMAL,32,L"en-US",&font));
        check(font->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER));
        ComPtr<ID2D1SolidColorBrush> brush;
        check(dc->CreateSolidColorBrush(D2D1::ColorF(D2D1::ColorF::White),&brush));
        paint([&]{
            auto b=brush.Get();
            dc->DrawRoundedRectangle(D2D1::RoundedRect({3,14,40,40},3,3),b,2);
            dc->DrawLine({21.5f,40},{21.5f,46},b,2);dc->DrawLine({13,46},{30,46},b,2);
            dc->DrawEllipse(D2D1::Ellipse({21.5f,27},7,7),b,1.6f);
            dc->FillEllipse(D2D1::Ellipse({21.5f,27},3,3),b);
            dc->DrawText(L"ScreenRec",9,font.Get(),D2D1::RectF(56,0,(float)w,(float)h),b);
        });
    }
};
API Layer* OpenLayer(HWND hwnd,int w,int h,int mode,const void* source,const void* previous){
    try{
        auto l=std::make_unique<Layer>(hwnd,w,h);
        if(mode==0){if(previous)l->page(previous,false);l->page(source,true);}
        if(mode==1)l->banner(source);
        if(mode==2)l->brand();
        check(l->comp()->Commit());return l.release();
    }catch(...){return nullptr;}
}
API int StepBanner(Layer* layer,float amount,float visible){
    try{layer->step(amount,visible);return 1;}catch(...){return 0;}
}
API void CloseLayer(Layer* l){delete l;}
