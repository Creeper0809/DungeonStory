#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <d3d11_4.h>
#include <dxgi.h>
#include <cstdio>
#include <cstring>
#include <limits>
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D11.h"

namespace {
constexpr int Capacity = 600000, QueryCount = 64;
enum Status { Marked, Recording, Pending, Ready, Disjoint, DeviceMissing, QueryError, RingFull, DeviceReset, InvalidInterval };
const char* const StatusName[] = {"marked", "recording", "pending", "ready", "disjoint",
    "deviceMissing", "queryError", "ringFull", "deviceReset", "invalidInterval"};
struct Frame {
    LONG64 mark, callback, start, end, submitted, lastNotReady, noticed;
    LONG64 signalBefore, independentLower, independentUpper;
    UINT64 gpuStart, gpuEnd, gpuFrequency;
    HRESULT timelineHr;
    DWORD mainThread, beginThread, endThread;
    HRESULT hr;
    Status status;
};
struct QuerySet {
    ID3D11Query *disjoint, *start, *end, *fence;
    int frame;
    bool submitted;
};
Frame frames[Capacity];
QuerySet queries[QueryCount];
int head, count;
LONG firstFrame = -1, lastFrame = -1;
IUnityInterfaces* unity;
IUnityGraphics* graphics;
ID3D11Device* device; // borrowed until reset
ID3D11DeviceContext* context; // owned
SRWLOCK renderLock = SRWLOCK_INIT, timelineWrite = SRWLOCK_INIT;
ID3D11DeviceContext4* context4;
ID3D11Fence* timeline;
HANDLE stopSampler, sampler;
LONG lastSignaled = -1;
int firstSignalIndex;
HRESULT timelineSetup = E_PENDING;

LONG64 now() { LARGE_INTEGER t; QueryPerformanceCounter(&t); return t.QuadPart; }
template<class T> void release(T*& ref) { if (ref) { ref->Release(); ref = nullptr; } }
// The worker owns no immediate context. Only the atomic frame index crosses from
// the render thread; work published through it stays alive until the worker exits.
DWORD WINAPI sampleTimeline(void*) {
    int next = firstSignalIndex;
    UINT64 previousValue = 0;
    LONG64 previousStart = 0, previousEnd = 0;
    HANDLE timer = CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
    LARGE_INTEGER due; due.QuadPart = -10000;
    if (timer && !SetWaitableTimer(timer, &due, 1, nullptr, nullptr, FALSE)) { CloseHandle(timer); timer = nullptr; }
    HANDLE handles[2] = { stopSampler, timer };
    for (;;) {
        DWORD wait = timer ? WaitForMultipleObjects(2, handles, FALSE, INFINITE) : WaitForSingleObject(stopSampler, 1);
        if (wait == WAIT_OBJECT_0 || wait == WAIT_FAILED) break;
        int published = InterlockedCompareExchange(&lastSignaled, -1, -1);
        if (published < next) continue;
        LONG64 start = now();
        UINT64 value = timeline->GetCompletedValue();
        LONG64 end = now();
        if (value == ~static_cast<UINT64>(0)) break; // device removed; pending frames remain explicit
        int complete = value > static_cast<UINT64>(published) ? published : static_cast<int>(value)-1;
        if (next <= complete) {
            AcquireSRWLockExclusive(&timelineWrite);
            for (; next <= complete; ++next) {
                auto& r = frames[next];
                if (!r.signalBefore || FAILED(r.timelineHr)) continue;
                const auto target = static_cast<UINT64>(next)+1;
                // A lower bound needs an earlier sample that was actually below this fence.
                r.independentLower = previousValue < target && previousStart > r.signalBefore ? previousStart : r.signalBefore;
                r.independentUpper = previousValue >= target ? previousEnd : end;
            }
            ReleaseSRWLockExclusive(&timelineWrite);
        }
        previousStart = start; previousEnd = end; previousValue = value;
    }
    if (timer) CloseHandle(timer);
    return 0;
}
void startTimeline(int frame) {
    if (timelineSetup != E_PENDING) return;
    ID3D11Device5* device5 = nullptr;
    timelineSetup = device->QueryInterface(IID_PPV_ARGS(&device5));
    if (SUCCEEDED(timelineSetup)) timelineSetup = context->QueryInterface(IID_PPV_ARGS(&context4));
    if (SUCCEEDED(timelineSetup)) timelineSetup = device5->CreateFence(0, D3D11_FENCE_FLAG_NONE, IID_PPV_ARGS(&timeline));
    release(device5);
    if (FAILED(timelineSetup)) return;
    stopSampler = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!stopSampler) { timelineSetup = HRESULT_FROM_WIN32(GetLastError()); return; }
    firstSignalIndex = frame;
    sampler = CreateThread(nullptr, 0, sampleTimeline, nullptr, 0, nullptr);
    if (!sampler) timelineSetup = HRESULT_FROM_WIN32(GetLastError());
}
void resetDevice() {
    if (sampler) {
        // Lifecycle teardown only: never wait for a GPU fence or worker inside the frame probes.
        SetEvent(stopSampler);
        WaitForSingleObject(sampler, INFINITE);
        CloseHandle(sampler); sampler = nullptr;
    }
    if (stopSampler) { CloseHandle(stopSampler); stopSampler = nullptr; }
    release(timeline); release(context4);
    lastSignaled = -1; timelineSetup = E_PENDING;
    for (int n = 0; n < count; ++n) frames[queries[(head + n) % QueryCount].frame].status = DeviceReset;
    head = count = 0;
    for (auto& s : queries) {
        release(s.disjoint); release(s.start); release(s.end); release(s.fence);
    }
    release(context);
    device = nullptr;
}
void UNITY_INTERFACE_API deviceEvent(UnityGfxDeviceEventType kind) {
    if (kind == kUnityGfxDeviceEventShutdown || kind == kUnityGfxDeviceEventBeforeReset) {
        AcquireSRWLockExclusive(&renderLock);
        resetDevice();
        ReleaseSRWLockExclusive(&renderLock);
    }
}
bool getContext() {
    if (context) return true;
    if (!unity || !graphics || graphics->GetRenderer() != kUnityGfxRendererD3D11) return false;
    auto* api = unity->Get<IUnityGraphicsD3D11>();
    device = api ? api->GetDevice() : nullptr;
    if (device) device->GetImmediateContext(&context);
    return context != nullptr;
}
HRESULT create(D3D11_QUERY kind, ID3D11Query*& query) {
    if (query) return S_OK;
    D3D11_QUERY_DESC desc = {kind, 0};
    return device->CreateQuery(&desc, &query);
}
void poll() {
    while (count && queries[head].submitted) {
        auto& s = queries[head];
        auto& r = frames[s.frame];
        BOOL finished = FALSE;
        // The event fence follows the end timestamp, disjoint End and all earlier camera work.
        LONG64 checking = now();
        HRESULT hr = context->GetData(s.fence, &finished, sizeof(finished), D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if (hr == S_FALSE || (hr == S_OK && !finished)) { r.lastNotReady = checking; return; }
        if (hr == S_OK && !r.noticed) r.noticed = now();
        D3D11_QUERY_DATA_TIMESTAMP_DISJOINT frequency = {};
        if (hr == S_OK) hr = context->GetData(s.disjoint, &frequency, sizeof(frequency), D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if (hr == S_OK) hr = context->GetData(s.start, &r.gpuStart, sizeof(r.gpuStart), D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if (hr == S_OK) hr = context->GetData(s.end, &r.gpuEnd, sizeof(r.gpuEnd), D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if (hr == S_FALSE) return;
        r.hr = hr;
        r.gpuFrequency = frequency.Frequency;
        if (FAILED(hr)) r.status = QueryError;
        else if (frequency.Disjoint) r.status = Disjoint;
        else if (!frequency.Frequency || r.gpuEnd < r.gpuStart) r.status = InvalidInterval;
        else r.status = Ready;
        head = (head + 1) % QueryCount;
        --count;
    }
}
void begin(int i, LONG64 entered) {
    auto& r = frames[i];
    if (r.callback) return;
    r.callback = entered;
    r.beginThread = GetCurrentThreadId();
    if (!getContext()) r.status = DeviceMissing;
    else {
        startTimeline(i);
        poll();
        if (count == QueryCount) r.status = RingFull;
        else {
            auto& s = queries[(head + count) % QueryCount];
            HRESULT hr = create(D3D11_QUERY_TIMESTAMP_DISJOINT, s.disjoint);
            if (SUCCEEDED(hr)) hr = create(D3D11_QUERY_TIMESTAMP, s.start);
            if (SUCCEEDED(hr)) hr = create(D3D11_QUERY_TIMESTAMP, s.end);
            if (SUCCEEDED(hr)) hr = create(D3D11_QUERY_EVENT, s.fence);
            r.hr = hr;
            if (FAILED(hr)) r.status = QueryError;
            else {
                s.frame = i;
                s.submitted = false;
                ++count;
                context->Begin(s.disjoint);
                context->End(s.start);
                r.status = Recording;
            }
        }
    }
    r.start = now();
}
void finish(int i, LONG64 entered) {
    auto& r = frames[i];
    if (r.end) return;
    r.end = entered;
    r.endThread = GetCurrentThreadId();
    if (r.status == Recording && count) {
        auto& s = queries[(head + count - 1) % QueryCount];
        if (s.frame != i || s.submitted) r.status = InvalidInterval;
        else {
            context->End(s.end);
            context->End(s.disjoint);
            context->End(s.fence);
            r.submitted = now();
            r.status = Pending;
            s.submitted = true;
        }
    }
    r.timelineHr = context ? timelineSetup : E_NOINTERFACE;
    if (context && SUCCEEDED(timelineSetup)) {
        r.signalBefore = now();
        r.timelineHr = context4->Signal(timeline, static_cast<UINT64>(i)+1);
        if (SUCCEEDED(r.timelineHr)) InterlockedExchange(&lastSignaled, i);
    }
}
void UNITY_INTERFACE_API render(int key) {
    LONG64 entered = now();
    AcquireSRWLockExclusive(&renderLock);
    if (key == 0) {
        if (context) poll();
    } else if (key != INT_MIN) {
        int frame = (key > 0 ? key : -key) - 1;
        LONG first = InterlockedCompareExchange(&firstFrame, -1, -1);
        int i = frame - first;
        if (first >= 0 && i >= 0 && i < Capacity && InterlockedCompareExchange64(&frames[i].mark, 0, 0)) {
            if (key > 0) begin(i, entered); else finish(i, entered);
        }
    }
    ReleaseSRWLockExclusive(&renderLock);
}
double milliseconds(LONG64 a, LONG64 b, double factor) { return a && b ? (b - a) * factor : -1; }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* interfaces) {
    unity = interfaces;
    graphics = unity->Get<IUnityGraphics>();
    if (graphics) graphics->RegisterDeviceEventCallback(deviceEvent);
}
extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload() {
    if (graphics) graphics->UnregisterDeviceEventCallback(deviceEvent);
    AcquireSRWLockExclusive(&renderLock);
    resetDevice();
    graphics = nullptr; unity = nullptr;
    ReleaseSRWLockExclusive(&renderLock);
}
#define QA_EXPORT extern "C" __declspec(dllexport)
QA_EXPORT UnityRenderingEvent __cdecl GetWorldRenderEvent() { return render; }
QA_EXPORT int __cdecl WorldMarkCamera(int frameId) {
    if (frameId < 0 || frameId == INT_MAX) return 0;
    LONG first = InterlockedCompareExchange(&firstFrame, frameId, -1);
    int index = first == -1 ? 0 : frameId - first;
    if (index < 0 || index >= Capacity || frameId <= lastFrame) return 0;
    frames[index].mainThread = GetCurrentThreadId();
    InterlockedExchange64(&frames[index].mark, now());
    lastFrame = frameId;
    return 1;
}
// Called by the same main thread as WorldMarkCamera, after the measurement window.
// A final queued callback may still be pending. Snapshot missing/pending states honestly.
QA_EXPORT int __cdecl WorldDumpRender(const wchar_t* path) {
    if (!path || firstFrame < 0) return 0;
    const int length = lastFrame - firstFrame + 1;
    const size_t bytes = sizeof(Frame) * length;
    auto* copy = static_cast<Frame*>(HeapAlloc(GetProcessHeap(), 0, bytes));
    if (!copy) return 0;
    AcquireSRWLockShared(&renderLock);
    AcquireSRWLockShared(&timelineWrite);
    std::memcpy(copy, frames, bytes);
    ReleaseSRWLockShared(&timelineWrite);
    ReleaseSRWLockShared(&renderLock);
    FILE* f = nullptr;
    _wfopen_s(&f, path, L"wb");
    bool ok = f != nullptr;
    LARGE_INTEGER hz;
    QueryPerformanceFrequency(&hz);
    const double factor = 1000.0 / hz.QuadPart;
    if (ok) ok = std::fprintf(f, "frame\tstatus\thr\tqpcFrequency\tmarkQpc\tbeginCallbackQpc\trenderStartQpc\trenderEndQpc\tendSubmittedQpc\tlastFenceNotReadyQpc\tfenceNoticedQpc\tmainTid\tbeginRenderTid\tendRenderTid\tenqueueToRenderMs\trenderBracketMs\tgpuStart\tgpuEnd\tgpuFrequency\tgpuBracketMs\tfenceNoticedAfterEndMs\ttimelineStatus\ttimelineHr\tfenceSignalBeforeQpc\tindependentFenceLowerQpc\tindependentFenceUpperQpc\tindependentFenceWidthMs\n") >= 0;
    for (int i = 0; ok && i < length; ++i) {
        const auto& r = copy[i];
        if (!r.mark) continue;
        double gpuMs = r.status == Ready ? (r.gpuEnd - r.gpuStart) * (1000.0 / r.gpuFrequency) : -1;
        const char* timelineStatus = !r.end ? "noEnd" : FAILED(r.timelineHr) ? "unavailable" :
            r.independentUpper ? "observed" : "pending";
        ok = std::fprintf(f, "%d\t%s\t%08lX\t%lld\t%lld\t%lld\t%lld\t%lld\t%lld\t%lld\t%lld\t%lu\t%lu\t%lu\t%.7f\t%.7f\t%llu\t%llu\t%llu\t%.7f\t%.7f\t%s\t%08lX\t%lld\t%lld\t%lld\t%.7f\n",
            firstFrame+i, StatusName[r.status], static_cast<unsigned long>(r.hr), hz.QuadPart, r.mark,
            r.callback, r.start, r.end, r.submitted, r.lastNotReady, r.noticed, r.mainThread,
            r.beginThread, r.endThread, milliseconds(r.mark,r.callback,factor), milliseconds(r.start,r.end,factor),
            r.gpuStart, r.gpuEnd, r.gpuFrequency, gpuMs, milliseconds(r.submitted,r.noticed,factor),
            timelineStatus, static_cast<unsigned long>(r.timelineHr), r.signalBefore, r.independentLower,
            r.independentUpper, milliseconds(r.independentLower,r.independentUpper,factor)) >= 0;
    }
    if (f && std::fclose(f)) ok = false;
    HeapFree(GetProcessHeap(), 0, copy);
    return ok ? 1 : 0;
}
