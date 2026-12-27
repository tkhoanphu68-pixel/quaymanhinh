#pragma once
#include <vector>
#include <cstring>
#include <cmath>
#include <algorithm>
#include <cstdint>
namespace capture4 {
// Producer and consumer serialize only packet copies, never the audio callback's
// wait. Capacity is rounded to a whole number of interleaved sample frames.
class Ring {
    std::vector<unsigned char> store;
    size_t first=0, used=0;
public:
    size_t size()const{return used;}
    void clear(){first=used=0;}
    void reset(size_t count){store.resize(count);clear();}
    bool push(const unsigned char* p,size_t n) {
        if(store.empty())return false;
        bool ok=n<=store.size()-used;
        if(n>store.size()){if(p)p+=n-store.size();n=store.size();}
        size_t discard=used+n>store.size()?used+n-store.size():0;
        first=(first+discard)%store.size();used-=discard;
        size_t at=(first+used)%store.size(),a=(std::min)(n,store.size()-at);
        if(p){std::memcpy(store.data()+at,p,a);std::memcpy(store.data(),p+a,n-a);}
        else{std::memset(store.data()+at,0,a);std::memset(store.data(),0,n-a);}
        used+=n;return ok;
    }
    std::vector<unsigned char> read(size_t n,bool peek=false){
        n=(std::min)(used,n);if(!n)return {};
        std::vector<unsigned char> result(n);
        size_t a=(std::min)(n,store.size()-first);
        std::memcpy(result.data(),store.data()+first,a);
        std::memcpy(result.data()+a,store.data(),n-a);
        if(!peek){first=(first+n)%store.size();used-=n;}
        return result;
    }
};
struct Clock {
    uint64_t device=0,qpc=0;
    double correction=0,credit=0;
    void observe(uint64_t pos,uint64_t now,double rate) {
        if(!qpc||now<=qpc||pos<device){device=pos;qpc=now;return;}
        if(now-qpc<20000000)return;
        double drift=(pos-device)*1e7/((now-qpc)*rate)-1.;
        if(std::abs(drift)<.002)correction+=.125*(drift-correction);
        device=pos;qpc=now;
    }
    int frames(double base) {
        credit+=base*(1.+correction);
        int n=(int)credit;credit-=n;return n;
    }
};
struct Mixer {
    float env=0,gain=1;
    int16_t mix(int16_t sound,int16_t mic,float outVol,float inVol,bool gate) {
        if(gate) {
            float level=std::abs((float)mic);
            env+=(level-env)*(level>env?.04f:.0002f);
            float desired=env>275.f?1.f:.12f;
            gain+=(desired-gain)*(desired>gain?.006f:.0003f);
        }
        float value=(sound*outVol+mic*inVol*gain)/32768.f;
        float magnitude=std::abs(value);
        if(magnitude>.90f)value=std::copysign(1.f-.01f/(magnitude-.80f),value);
        return (int16_t)std::lround(value*32767.f);
    }
};
}
