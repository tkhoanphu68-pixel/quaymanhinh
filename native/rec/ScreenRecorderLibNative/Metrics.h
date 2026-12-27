#pragma once
#include <atomic>
#include <mutex>
#include <string>
namespace capture4 {
    extern std::atomic<int> frames;
    extern std::atomic<long long> missed, skew, overruns;
    extern std::wstring encoder;
    extern std::mutex metricGate;
}
