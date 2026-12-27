#include "../native/rec/ScreenRecorderLibNative/AudioRing.h"
#include <iostream>
#include <deque>
#include <random>
#define CHECK(x) do{if(!(x)){std::cerr<<"Failure on line "<<__LINE__<<"\n";return 1;}}while(0)
int main(){
    capture4::Ring r;
    r.reset(193);std::deque<unsigned char> ref;
    std::mt19937 rng(2048);
    for(int i=0;i<20000;++i){
        size_t count=rng()%300;
        if(rng()%2){
            std::vector<unsigned char> v(count);
            bool silent=rng()%7==0;
            for(auto& n:v){n=silent?0:(unsigned char)rng();ref.push_back(n);}
            CHECK(r.push(silent?nullptr:v.data(),count)==(ref.size()<=193));
            while(ref.size()>193)ref.pop_front();
        }else{
            bool peek=rng()%4==1;
            auto v=r.read(count,peek);
            CHECK(v.size()==(std::min)(count,ref.size()));
            CHECK(std::equal(v.begin(),v.end(),ref.begin()));
            if(!peek)ref.erase(ref.begin(),ref.begin()+v.size());
        }
        CHECK(r.size()==ref.size());
    }
    capture4::Clock c;
    long long n=0;
    for(int i=0;i<100000;++i)n+=c.frames(48000./59.94);
    CHECK(std::abs(n-100000*48000./59.94)<1.1);
    for(int i=0;i<200;++i)c.observe(96010LL*i,20000000LL*(i+1),48000);
    CHECK(c.correction>.00010&&c.correction<.00011);
    capture4::Mixer m;
    CHECK(m.mix(0,0,1,1,true)==0);
    CHECK(m.mix(32767,32767,1,1,false)>32000);
    CHECK(m.mix(-32768,-32768,1,1,false)<-32000);
    for(int i=0;i<10000;++i)m.mix(0,15,1,1,true);
    CHECK(m.mix(0,15,1,1,true)<4);
    std::cout<<"PASS ring buffer, silence, fractional clock, drift, limiter and gate\n";
}
