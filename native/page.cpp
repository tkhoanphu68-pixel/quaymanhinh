// No libc / std / os module, remote loaders or host objects exposed to scripts.
#include <litehtml.h>
#include <quickjs.h>
#include <algorithm>
#include <chrono>
#include <cstring>
#include <string>
#ifdef _WIN32
#define API extern "C" __declspec(dllexport)
#else
#define API extern "C"
#endif
using namespace litehtml;
using Paint=int (*)(int,const char*,int,int,int,int,int,int,unsigned);
static unsigned argb(web_color c){return unsigned(c.alpha)<<24|c.red<<16|c.green<<8|c.blue;}
struct Banner final:document_container{
    Paint paint;
    explicit Banner(Paint p):paint(p){}
    uint_ptr create_font(const char*,int sz,int wt,font_style,unsigned,font_metrics* fm)override{
        sz=std::clamp(sz,9,32);
        if(fm){fm->height=sz*5/4;fm->ascent=sz;fm->descent=fm->height-sz;fm->x_height=sz/2;fm->draw_spaces=true;}
        return sz+(wt>=600?256:0);
    }
    void delete_font(uint_ptr)override{}
    int text_width(const char* s,uint_ptr f)override{return paint(0,s,f&255,f>>8,0,0,0,0,0);}
    void draw_text(uint_ptr,const char* s,uint_ptr f,web_color c,const position& p)override{
        paint(1,s,f&255,f>>8,p.x,p.y,p.width,p.height,argb(c));
    }
    int pt_to_px(int n)const override{return n*4/3;}
    int get_default_font_size()const override{return 14;}
    const char* get_default_font_name()const override{return "Segoe UI";}
    void draw_list_marker(uint_ptr,const list_marker&)override{}
    void load_image(const char*,const char*,bool)override{}
    void get_image_size(const char*,const char*,size& s)override{s.width=s.height=0;}
    void draw_background(uint_ptr,const std::vector<background_paint>& list)override{
        for(auto& item:list)if(item.color.alpha){
            auto p=item.clip_box;paint(2,"",0,0,p.x,p.y,p.width,p.height,argb(item.color));
        }
    }
    void draw_borders(uint_ptr,const borders&,const position&,bool)override{}
    void set_caption(const char*)override{}
    void set_base_url(const char*)override{}
    void link(const document::ptr&,const element::ptr&)override{}
    void on_anchor_click(const char*,const element::ptr&)override{}
    void set_cursor(const char*)override{}
    void transform_text(string&,text_transform)override{}
    void import_css(string&,const string&,string&)override{}
    void set_clip(const position&,const border_radiuses&)override{}
    void del_clip()override{}
    void get_client_rect(position& p)const override{p=position(0,0,480,88);}
    element::ptr create_element(const char*,const string_map&,const document::ptr&)override{return nullptr;}
    void get_media_features(media_features& m)const override{m.type=media_type_screen;m.width=m.device_width=480;m.height=m.device_height=88;m.resolution=96;m.color=8;}
    void get_language(string& l,string& c)const override{l="en";c="US";}
};
using Clock=std::chrono::steady_clock;
static int interrupt(JSRuntime*,void* ptr){return Clock::now()>*static_cast<Clock::time_point*>(ptr);}
static bool run(const char* program,std::string& body){
    auto deadline=Clock::now()+std::chrono::milliseconds(50);
    JSRuntime* r=JS_NewRuntime();if(!r)return false;
    JS_SetMemoryLimit(r,4*1024*1024);JS_SetMaxStackSize(r,256*1024);
    JS_SetInterruptHandler(r,interrupt,&deadline);
    JSContext* c=JS_NewContext(r);if(!c){JS_FreeRuntime(r);return false;}
    JSValue result=JS_Eval(c,program,std::strlen(program),"page.html",JS_EVAL_TYPE_GLOBAL);
    bool ok=!JS_IsException(result);
    if(JS_IsString(result)){
        size_t len=0;
        const char* replacement=JS_ToCStringLen(c,&len,result);
        ok=replacement && len<=32768;
        if(ok && len)body.assign(replacement,len);
        JS_FreeCString(c,replacement);
    }
    JS_FreeValue(c,result);JS_FreeContext(c);JS_FreeRuntime(r);
    return ok;
}
API int Layout(const char* markup,const char* program,Paint callback){
    try{
        if(!markup||!program||!callback||std::strlen(markup)>32768||std::strlen(program)>65536)return 0;
        std::string body(markup);
        if(*program&&!run(program,body))return 0;
        Banner b(callback);
        auto doc=document::createFromString(body.c_str(),&b);
        if(!doc)return 0;
        doc->render(480);position clip(0,0,480,88);doc->draw(0,0,0,&clip);
        return 1;
    }catch(...){return 0;}
}
