#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <winhttp.h>
#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Data.Xml.Dom.h>
#include <winrt/Windows.UI.Notifications.h>
#include <string>
#include <fstream>
#include <array>
#include <shlobj.h>
#include <filesystem>
#pragma comment(lib,"advapi32.lib")
using namespace winrt::Windows::UI::Notifications;
struct Connection {HINTERNET h;~Connection(){if(h)WinHttpCloseHandle(h);}};
using Version=std::array<unsigned,3>;
static bool parse(std::string s,Version& v) {
    if(s.empty()||s.size()>32)return false;
    if(s.front()=='v')s.erase(0,1);
    char tail[2]{};
    return s.find_first_not_of("0123456789.")==std::string::npos &&
        sscanf_s(s.c_str(),"%u.%u.%u%1s",&v[0],&v[1],&v[2],tail,2u)==3;
}
static std::string readVersion(){
    Connection session{WinHttpOpen(L"ScreenRecUpdater/4",WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,nullptr,nullptr,0)};
    if(!session.h)return {};
    WinHttpSetTimeouts(session.h,3000,4000,5000,5000);
    Connection conn{WinHttpConnect(session.h,L"github.com",443,0)};
    if(!conn.h)return {};
    Connection req{WinHttpOpenRequest(conn.h,L"GET",L"/tkhoanphu68-pixel/quaymanhinh/releases/latest/download/update.json",
        nullptr,nullptr,nullptr,WINHTTP_FLAG_SECURE)};
    if(!req.h||!WinHttpSendRequest(req.h,nullptr,0,nullptr,0,0,0)||!WinHttpReceiveResponse(req.h,nullptr))return {};
    DWORD code=0,size=sizeof(code);
    if(!WinHttpQueryHeaders(req.h,WINHTTP_QUERY_STATUS_CODE|WINHTTP_QUERY_FLAG_NUMBER,nullptr,&code,&size,nullptr)||code!=200)return {};
    std::string body;char block[2048];DWORD n=0;
    do{
        if(!WinHttpReadData(req.h,block,sizeof(block),&n)||body.size()+n>65536)return {};
        body.append(block,n);
    }while(n);
    auto p=body.find("\"tag_name\"");if(p==std::string::npos)return {};
    p=body.find(':',p+10);if(p==std::string::npos)return {};
    p=body.find('"',p+1);if(p==std::string::npos)return {};
    auto end=body.find('"',p+1);if(end==std::string::npos)return {};
    return body.substr(p+1,end-p-1);
}
int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR,int){
    try{
        if(auto m=OpenMutexW(SYNCHRONIZE,FALSE,L"ScreenRecRecording")){CloseHandle(m);return 0;}
        wchar_t dir[MAX_PATH]{};
        if(FAILED(SHGetFolderPathW(nullptr,CSIDL_APPDATA,nullptr,0,dir)))return 0;
        auto root=std::filesystem::path(dir)/L"ScreenRec";
        if(std::filesystem::exists(root/L"notifications.off"))return 0;
        wchar_t path[32768]{};
        if(!GetModuleFileNameW(nullptr,path,32768))return 1;
        auto dll=std::filesystem::path(path).parent_path()/L"ScreenRec.dll";
        DWORD ignored=0,bytes=GetFileVersionInfoSizeW(dll.c_str(),&ignored);
        if(!bytes||bytes>1024*1024)return 1;
        std::string data(bytes,0);VS_FIXEDFILEINFO* info=nullptr;UINT len=0;
        if(!GetFileVersionInfoW(dll.c_str(),0,bytes,data.data())||
           !VerQueryValueW(data.data(),L"\\",reinterpret_cast<void**>(&info),&len)||len<sizeof(*info))return 1;
        Version installed{HIWORD(info->dwFileVersionMS),LOWORD(info->dwFileVersionMS),HIWORD(info->dwFileVersionLS)};
        auto version=readVersion();Version latest{};
        if(!parse(version,latest)||latest<=installed)return 0;
        if(auto m=OpenMutexW(SYNCHRONIZE,FALSE,L"ScreenRecRecording")){CloseHandle(m);return 0;}
        constexpr wchar_t key[]=L"Software\\FluxCM\\ScreenRecAgent";
        wchar_t last[64]{};DWORD capacity=sizeof(last);
        RegGetValueW(HKEY_CURRENT_USER,key,L"Last",RRF_RT_REG_SZ,nullptr,last,&capacity);
        std::wstring label(version.begin(),version.end());
        if(label==last)return 0;
        std::string lang;std::ifstream language(root/L"language.txt");language>>lang;
        bool vi=lang.find("vi")!=std::string::npos;
        std::wstring xml=L"<toast activationType='protocol' launch='screenrec-update:open'><visual><binding template='ToastGeneric'><text>ScreenRec "+label+
            L"</text><text>"+(vi?L"Có phiên bản mới. Bấm để xem bản cập nhật.":L"An update is available. Click to review it.")+L"</text></binding></visual></toast>";
        winrt::init_apartment();
        winrt::Windows::Data::Xml::Dom::XmlDocument doc;doc.LoadXml(xml);
        auto notifier=ToastNotificationManager::CreateToastNotifier(L"FluxCM.ScreenRec");
        if(notifier.Setting()!=NotificationSetting::Enabled)return 0;
        notifier.Show(ToastNotification(doc));
        RegSetKeyValueW(HKEY_CURRENT_USER,key,L"Last",REG_SZ,label.c_str(),DWORD((label.size()+1)*2));
        return 0;
    }catch(...){return 1;}
}
